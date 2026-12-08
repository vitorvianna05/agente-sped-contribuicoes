using System.Globalization;
using System.Text;
using Api.Agente.A2a.Contracts;
using Api.Agente.Analise;
using Api.Agente.Contracts;
using Api.Agente.Domain.Validacao;

namespace Api.Agente.A2a;

/// <summary>Resultado de um documento: análise executada ou falha de leitura antes dela.</summary>
internal sealed record ResultadoDocumentoSofia(DocumentoSofia Documento, AnaliseResult? Analise, string? FalhaLeitura = null)
{
    public string Status => Analise?.Status ?? "failed";
    public string? Codigo => Analise?.ErrorCode ?? FalhaLeitura;
}

/// <summary>
/// AA006: análise de arquivo (contrato 2.1) → ResultadoAnaliseSofia 1.0, sem LLM decidir metadados.
/// Ocorrência → achado (idAchado = documento + regra + linha); contagens e resumo → analise; limitações → observacoes.
/// Status: todos completed → concluido; nenhum completed/partial → erro; demais → parcial.
/// Severidade fica nula até acordo com a SOFIA (plan.md, "Mapeamento da análise").
/// </summary>
internal static class SofiaResultadoMapper
{
    public const string AvisoConformidade = "Leitura estrutural e validação por catálogo de regras; não constitui parecer de conformidade fiscal e exige revisão humana.";

    public static ResultadoAnaliseSofia Mapear(SolicitacaoAnaliseSofia solicitacao, IReadOnlyList<ResultadoDocumentoSofia> documentos, AgenteSofia agente)
    {
        ArgumentNullException.ThrowIfNull(solicitacao);
        ArgumentNullException.ThrowIfNull(documentos);
        var achados = new List<AchadoSofia>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var analise = new StringBuilder();
        var observacoes = new List<string>();
        for (var indice = 0; indice < documentos.Count; indice++)
        {
            var item = documentos[indice];
            var documento = item.Documento;
            if (item.Analise is not { } resultado || item.Status is "failed" or "unsupported")
            {
                var codigo = item.Codigo ?? "DEPENDENCY_UNAVAILABLE";
                analise.Append(CultureInfo.InvariantCulture, $"Documento {documento.IdDocumento}: não analisado ({codigo}). {CatalogoErros.Explicar(codigo).Summary}\n");
            }
            else
            {
                var contagem = resultado.FindingCounts;
                analise.Append(CultureInfo.InvariantCulture,
                    $"Documento {documento.IdDocumento}: análise {(resultado.Status == "completed" ? "concluída" : "parcial")}; {contagem.Erro} erro(s), {contagem.Alerta} alerta(s) e {contagem.Informativo} ocorrência(s) informativa(s).");
                if (resultado.Summary is { } resumo) { analise.Append(" Resumo: ").Append(resumo.Text); }
                analise.Append('\n');
            }

            foreach (var ocorrencia in item.Analise?.Findings ?? [])
            {
                var id = Unico(ids, $"d{indice + 1}-{ocorrencia.RuleCode}-L{ocorrencia.LineNumber?.ToString(CultureInfo.InvariantCulture) ?? "0"}");
                achados.Add(new AchadoSofia(id, ocorrencia.Message, [documento.IdDocumento], Evidencias(ocorrencia)));
            }

            if (item.Analise is { } analisado)
            {
                observacoes.AddRange(analisado.Limitations.Select(limitacao => $"{documento.IdDocumento}: {limitacao}"));
                var naoRealizadas = analisado.Rules.NotPerformed.Count(regra => regra.Reason != MotivoNaoRealizada.Desativada);
                if (naoRealizadas > 0) { observacoes.Add($"{documento.IdDocumento}: {naoRealizadas} regra(s) não realizada(s)"); }
                if (analisado.FindingsTruncated) { observacoes.Add($"{documento.IdDocumento}: lista de ocorrências truncada no limite configurado"); }
            }
        }

        analise.Append(AvisoConformidade);
        var status = documentos.All(item => item.Status == "completed") ? "concluido"
            : documentos.Any(item => item.Status is "completed" or "partial") ? "parcial" : "erro";
        var falha = documentos.FirstOrDefault(item => item.Status is "failed" or "unsupported");
        var erro = status == "concluido" || falha is null ? null
            : new ErroSofia(falha.Codigo ?? "DEPENDENCY_UNAVAILABLE", CatalogoErros.Explicar(falha.Codigo ?? "DEPENDENCY_UNAVAILABLE").Summary);
        return new ResultadoAnaliseSofia(SofiaContrato.Versao, solicitacao.IdExecucao, solicitacao.IdSolicitacao, agente, status,
            analise.ToString(), [.. achados], [.. observacoes], erro);
    }

    // Evidência é a localização e os valores do próprio documento recebido, nunca texto gerado.
    private static string[] Evidencias(Ocorrencia ocorrencia)
    {
        var partes = new List<string>();
        if (ocorrencia.LineNumber is { } linha) { partes.Add(string.Create(CultureInfo.InvariantCulture, $"linha {linha}")); }
        if (!string.IsNullOrWhiteSpace(ocorrencia.Record)) { partes.Add($"registro {ocorrencia.Record}"); }
        if (!string.IsNullOrWhiteSpace(ocorrencia.Field)) { partes.Add($"campo {ocorrencia.Field}"); }
        if (ocorrencia.Found is not null) { partes.Add($"encontrado '{ocorrencia.Found}'"); }
        if (ocorrencia.Expected is not null) { partes.Add($"esperado '{ocorrencia.Expected}'"); }
        var regra = string.Create(CultureInfo.InvariantCulture, $"regra {ocorrencia.RuleCode} v{ocorrencia.RuleVersion} ({ocorrencia.Severity})");
        return partes.Count == 0 ? [regra] : [string.Join("; ", partes), regra];
    }

    private static string Unico(HashSet<string> ids, string base_)
    {
        var id = base_;
        for (var sufixo = 2; !ids.Add(id); sufixo++) { id = string.Create(CultureInfo.InvariantCulture, $"{base_}-{sufixo}"); }
        return id;
    }
}
