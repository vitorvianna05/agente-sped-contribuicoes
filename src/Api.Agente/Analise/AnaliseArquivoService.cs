using Api.Agente.Contracts;
using Api.Agente.Domain.Validacao;
using Api.Agente.Infrastructure.Consumption;
using Api.Agente.Infrastructure.Persistence;
using Api.Agente.Llm;
using Api.Agente.Validacao;
using Api.Agente.Validacao.Leiaute;
using Api.Agente.Validacao.Regras;
using Microsoft.Extensions.Options;

namespace Api.Agente.Analise;

/// <summary>
/// Análise de arquivo (constitution 1.2.0, §3): leitura → perfil → catálogo de regras → resumo opcional validado.
/// Não consulta a RAG. Falha do resumo não altera os resultados determinísticos.
/// </summary>
internal sealed class AnaliseArquivoService(ISpedParser parser, MotorDeRegras motor, IOptions<LayoutPolicyOptions> layouts, MeasuredLlm llm,
    IAnalysisLedger ledger, IOptions<AgentDataOptions> configured, IOptions<ValidacaoOptions> validacao, ExplicadorErros explicador)
{
    private static readonly string[] Envelope = ["EFD.ARQ.001", "EFD.ARQ.002", "EFD.ARQ.003", "EFD.ARQ.004"];
    private static readonly string[] SempreLimitado = ["FISCAL_SUFFICIENCY_NOT_ASSESSED", "CATALOG_NOT_FISCALLY_APPROVED"];

    public async Task<AnaliseResult> AnalisarAsync(Stream arquivo, bool resumo, ExecutionIdentity identity, CancellationToken token)
    {
        await ledger.StartAsync(identity, OperationTypes.Analise, token); // Sem auditoria configurada não analisar.
        AnaliseResult resultado;
        try
        {
            var documento = await parser.ReadAsync(arquivo, token);
            var contexto = new ContextoValidacao(documento, EsquemaLeiaute.Efd006, layouts.Value.Profiles.Select(perfil => perfil.ToDomain()).ToArray());
            var validacaoArquivo = motor.Executar(contexto);
            var (status, codigo) = Classificar(validacaoArquivo);
            var limitacoes = new List<string>(SempreLimitado);
            if (validacaoArquivo.FindingsTruncated) { limitacoes.Add("FINDINGS_TRUNCATED"); }
            var regras = new RegrasExecutadas(validacaoArquivo.CatalogVersion, validacaoArquivo.Executed, validacaoArquivo.NotPerformed);
            var perfil = contexto.PerfilAplicavel is { } aplicavel
                ? new PerfilLeiaute(aplicavel.DocumentType, aplicavel.KnowledgeLayoutVersion, aplicavel.ApprovalReference) : null;
            ResumoDraft? sintese = null;
            if (resumo && status is "completed" or "partial")
            {
                try
                {
                    var payload = ResumoValidator.Payload(validacaoArquivo.Findings, regras, perfil, Math.Max(1, validacao.Value.MaxOcorrenciasResumo));
                    sintese = await llm.GenerateAsync(identity, LlmPrompts.Resumo(payload), json => ResumoValidator.Read(json, validacaoArquivo.Findings), token);
                }
                catch (AnalysisException exception) when (exception.Code.StartsWith("LLM_", StringComparison.Ordinal))
                {
                    limitacoes.Add("SUMMARY_UNAVAILABLE");
                    status = "partial";
                }
            }
            var documentoAnalisado = new DocumentoAnalisado(documento.Encoding, documento.Sha256, documento.BytesRead, documento.PhysicalLineCount,
                documento.DeclaredLayoutCode, contexto.Inicio, contexto.Fim, perfil);
            var explicacao = codigo is null ? null : await explicador.ExplicarAsync(identity, OperationTypes.Analise, status, codigo,
                validacaoArquivo.Findings, null, resumo, false, token);
            resultado = Montar(status, codigo, documentoAnalisado, regras, validacaoArquivo.Findings, validacaoArquivo.FindingsTruncated, sintese, limitacoes, explicacao);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            using var registro = new CancellationTokenSource(TimeSpan.FromSeconds(configured.Value.TimeoutSeconds));
            await ledger.CompleteAsync(identity, "cancelled", "OPERATION_CANCELLED", registro.Token);
            throw;
        }
        catch (BadHttpRequestException exception) when (exception.StatusCode == 413)
        {
            using var registro = new CancellationTokenSource(TimeSpan.FromSeconds(configured.Value.TimeoutSeconds));
            await ledger.CompleteAsync(identity, "failed", "REQUEST_TOO_LARGE", registro.Token);
            throw;
        }
        catch (SpedReadException exception)
        {
            var explicacao = await explicador.ExplicarAsync(identity, OperationTypes.Analise, "failed", exception.Code, [], exception.LineNumber, resumo, false, token);
            resultado = Montar("failed", exception.Code, null, new(MotorDeRegras.VersaoCatalogo, [], []), [], false, null, [.. SempreLimitado], explicacao);
        }
        using var conclusao = new CancellationTokenSource(TimeSpan.FromSeconds(configured.Value.TimeoutSeconds));
        await ledger.CompleteAsync(identity, resultado.Status, resultado.ErrorCode, conclusao.Token);
        return resultado;

        AnaliseResult Montar(string status, string? codigo, DocumentoAnalisado? documento, RegrasExecutadas regras, Ocorrencia[] ocorrencias,
            bool truncadas, ResumoDraft? sintese, List<string> limitacoes, ErrorExplanation? explicacao)
        {
            var saida = new AnaliseResult(AnaliseResult.Versao, identity.ExecutionId, identity.CorrelationId, status, codigo, documento, regras,
                ocorrencias, ContagemOcorrencias.De(ocorrencias), truncadas, sintese, limitacoes.ToArray(), true, explicacao);
            saida.Validate();
            return saida;
        }
    }

    /// <summary>Envelope/COD_VER/período inválidos → failed; sem perfil → unsupported; regra não realizada (exceto desativada) → partial.</summary>
    internal static (string Status, string? Codigo) Classificar(ResultadoValidacao validacao)
    {
        var perfil = validacao.Findings.Where(item => item.RuleCode == "EFD.0000.001").ToArray();
        if (Envelope.Any(validacao.Falhou) || !validacao.Realizou("EFD.ARQ.004") || perfil.Any(item => item.Expected != Abertura0000Perfil.SemPerfil))
        { return ("failed", "STRUCTURAL_FAILURE"); }
        if (perfil.Length > 0) { return ("unsupported", "LAYOUT_NOT_SUPPORTED"); }
        return validacao.NotPerformed.Any(item => item.Reason != MotivoNaoRealizada.Desativada) ? ("partial", null) : ("completed", null);
    }
}
