using System.Text.Json;
using System.Text.Json.Nodes;
using Api.Agente.Analise;
using Api.Agente.Contracts;
using Api.Agente.Infrastructure.Consumption;
using Api.Agente.Infrastructure.Persistence;
using Api.Agente.Llm;
using Api.Agente.Mcp;
using Api.Agente.Mcp.Contracts;
using Microsoft.Extensions.Options;

namespace Api.Agente.Pesquisa;

internal sealed class PesquisaOptions
{
    public int MaxPerguntaCaracteres { get; set; } = 1000;
    public string? TipoDocumentoPadrao { get; set; }
    public string? VersaoLayoutPadrao { get; set; }
}

/// <summary>
/// Pesquisa de conhecimento (constitution 1.2.0, §3): pergunta → MCP busca/resolução → sem evidência sem LLM →
/// resposta validada com citações resolvidas.
/// </summary>
internal sealed class PesquisaService(IConhecimentoClient knowledge, MeasuredLlm llm, IAnalysisLedger ledger,
    IOptions<PesquisaOptions> options, IOptions<AgentDataOptions> configured, ExplicadorErros explicador)
{
    private static readonly string[] Limitacoes = ["FISCAL_SUFFICIENCY_NOT_ASSESSED"];

    public async Task<PesquisaResult> PesquisarAsync(PesquisaRequest pedido, ExecutionIdentity identity, CancellationToken token)
    {
        await ledger.StartAsync(identity, OperationTypes.Pesquisa, token);
        var chamadas = new List<KnowledgeTrace>();
        PesquisaResult resultado;
        ContextoPesquisa? contexto = null;
        try
        {
            contexto = Contexto(pedido);
            var pergunta = pedido.Pergunta?.Trim() ?? "";
            if (contexto is null || pergunta.Length == 0 || pergunta.Length > options.Value.MaxPerguntaCaracteres)
            {
                resultado = Montar("invalid_context", contexto is null ? "CONTEXT_REQUIRED" : "QUESTION_INVALID", null, []);
            }
            else
            {
                var encontrado = await Chamar("BuscarConhecimento", () => knowledge.SearchAsync(pergunta, contexto.TipoDocumento, contexto.VersaoLayout, identity.CorrelationId, token));
                if (encontrado.Status == "technical_failure") { throw new AnalysisException("KNOWLEDGE_REMOTE_FAILURE"); }
                if (encontrado.Status is "invalid_context" or "reference_unavailable")
                {
                    resultado = Montar("invalid_context", "KNOWLEDGE_CONTEXT_INVALID", null, []);
                }
                else if (encontrado.Evidences.Length == 0)
                {
                    resultado = Montar("no_evidence", null, null, []);
                }
                else
                {
                    var evidencias = await Resolver(encontrado.Evidences, contexto);
                    var resposta = await llm.GenerateAsync(identity, LlmPrompts.Resposta(RespostaValidator.Payload(pergunta, evidencias)),
                        json => RespostaValidator.Read(json, evidencias), token);
                    resultado = resposta.EvidenciaInsuficiente
                        ? Montar("no_evidence", null, null, evidencias.Select(Citacao.De).ToArray())
                        : Montar("answered", null, resposta.Resposta, resposta.Citacoes.Select(id => Citacao.De(evidencias.Single(item => item.ReferenceId == id))).ToArray());
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            using var registro = new CancellationTokenSource(TimeSpan.FromSeconds(configured.Value.TimeoutSeconds));
            await ledger.CompleteAsync(identity, "cancelled", "OPERATION_CANCELLED", registro.Token);
            throw;
        }
        catch (Exception exception) when (exception is AnalysisException or KnowledgeClientException)
        {
            var codigo = exception switch
            {
                AnalysisException { Code: MeasuredLlm.OutputInvalid } => "ANSWER_INVALID",
                AnalysisException known => known.Code,
                KnowledgeClientException known => known.Code,
                _ => "DEPENDENCY_UNAVAILABLE"
            };
            // Auditoria indisponível não vira resultado de negócio: propaga para 503.
            if (codigo is "AUDIT_UNAVAILABLE" or "AUDIT_NOT_CONFIGURED" or "EXECUTION_NOT_AVAILABLE") { throw; }
            resultado = Montar("failed", codigo, null, []);
        }
        if (resultado.Status != "answered")
        {
            // Sem evidência não há LLM (constitution 1.2.0): NO_EVIDENCE é explicado só pelo catálogo.
            var explicacao = await explicador.ExplicarAsync(identity, OperationTypes.Pesquisa, resultado.Status,
                resultado.ErrorCode ?? PesquisaResult.SemEvidencia, [], null, true, false, token);
            resultado = resultado with { ErrorExplanation = explicacao };
            resultado.Validate();
        }
        using var conclusao = new CancellationTokenSource(TimeSpan.FromSeconds(configured.Value.TimeoutSeconds));
        await ledger.CompleteAsync(identity, resultado.Status, resultado.ErrorCode, conclusao.Token);
        return resultado;

        PesquisaResult Montar(string status, string? codigo, string? resposta, Citacao[] citacoes)
        {
            // Explicação do catálogo como base; trocada pela versão explicada (IA ou sistema) antes de retornar.
            var saida = new PesquisaResult(PesquisaResult.Versao, identity.ExecutionId, identity.CorrelationId, status, codigo, contexto,
                resposta, citacoes, Limitacoes, chamadas.ToArray(), status == "answered" ? null : CatalogoErros.Explicar(codigo ?? PesquisaResult.SemEvidencia));
            saida.Validate();
            return saida;
        }

        async Task<KnowledgeEvidence[]> Resolver(KnowledgeEvidence[] evidencias, ContextoPesquisa alvo)
        {
            if (evidencias.Select(evidencia => evidencia.ReferenceId).Distinct().Count() != evidencias.Length)
            { throw new AnalysisException("KNOWLEDGE_REFERENCE_INVALID"); }
            foreach (var evidencia in evidencias)
            {
                if (evidencia.Applicability.DocumentType != alvo.TipoDocumento || evidencia.Applicability.LayoutVersion != alvo.VersaoLayout || evidencia.ReferenceState != "active")
                { throw new AnalysisException("KNOWLEDGE_CONTEXT_INVALID"); }
                var resolvido = await Chamar("ResolverReferencia", () => knowledge.ResolveAsync(evidencia.ReferenceId, identity.CorrelationId, token));
                var exato = resolvido.Evidences.SingleOrDefault();
                // Referência resolvida precisa ser idêntica à recuperada (exceto score, próprio do ranking).
                if (resolvido.Status != "evidence_found" || exato is null || exato.ReferenceState != "active" ||
                    !JsonNode.DeepEquals(JsonSerializer.SerializeToNode(exato with { Score = null }, AnalysisJson.Options),
                        JsonSerializer.SerializeToNode(evidencia with { Score = null }, AnalysisJson.Options)))
                { throw new AnalysisException("KNOWLEDGE_REFERENCE_INVALID"); }
            }
            return evidencias;
        }

        async Task<KnowledgeResult> Chamar(string operacao, Func<Task<KnowledgeResult>> invocar)
        {
            KnowledgeResult resposta;
            try { resposta = await invocar(); }
            catch (KnowledgeClientException exception) when (exception.RemoteCorrelationId is not null)
            {
                await Registrar(new KnowledgeTrace(operacao, exception.RemoteCorrelationId, "technical_failure", []));
                throw;
            }
            await Registrar(new KnowledgeTrace(operacao, resposta.CorrelationId, resposta.Status, resposta.Evidences.Select(evidencia => evidencia.ReferenceId).ToArray()));
            token.ThrowIfCancellationRequested();
            return resposta;
        }

        async Task Registrar(KnowledgeTrace trace)
        {
            using var registro = new CancellationTokenSource(TimeSpan.FromSeconds(configured.Value.TimeoutSeconds));
            await ledger.RecordKnowledgeAsync(identity, trace, registro.Token);
            chamadas.Add(trace);
        }
    }

    /// <summary>Contexto informado (ambos os campos) ou o padrão configurado; parcial ou ausente sem padrão → nulo.</summary>
    private ContextoPesquisa? Contexto(PesquisaRequest pedido)
    {
        var tipo = string.IsNullOrWhiteSpace(pedido.TipoDocumento) ? null : pedido.TipoDocumento.Trim();
        var versao = string.IsNullOrWhiteSpace(pedido.VersaoLayout) ? null : pedido.VersaoLayout.Trim();
        if (tipo is not null && versao is not null) { return new(tipo, versao); }
        if (tipo is not null || versao is not null) { return null; }
        var padrao = options.Value;
        return string.IsNullOrWhiteSpace(padrao.TipoDocumentoPadrao) || string.IsNullOrWhiteSpace(padrao.VersaoLayoutPadrao)
            ? null : new(padrao.TipoDocumentoPadrao, padrao.VersaoLayoutPadrao);
    }
}
