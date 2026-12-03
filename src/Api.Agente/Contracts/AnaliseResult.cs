using System.Text.Json;
using Api.Agente.Domain.Validacao;

namespace Api.Agente.Contracts;

/// <summary>Envelope da análise de arquivo, contrato 2.1 (contracts/analise-arquivo.md). Nunca afirma conformidade.</summary>
internal sealed record AnaliseResult(string ContractVersion, Guid ExecutionId, string CorrelationId, string Status, string? ErrorCode,
    DocumentoAnalisado? Document, RegrasExecutadas Rules, Ocorrencia[] Findings, ContagemOcorrencias FindingCounts, bool FindingsTruncated,
    ResumoDraft? Summary, string[] Limitations, bool HumanReviewRequired, ErrorExplanation? ErrorExplanation)
{
    public const string Versao = "2.1";

    public void Validate()
    {
        if (ContractVersion != Versao || ExecutionId == Guid.Empty || string.IsNullOrWhiteSpace(CorrelationId) || !HumanReviewRequired ||
            Status is not ("completed" or "partial" or "failed" or "unsupported") || Limitations.Length == 0 ||
            (Status is "failed" or "unsupported" && Summary is not null) ||
            (Status is "failed" or "unsupported") != (ErrorExplanation is not null) ||
            (ErrorExplanation is not null && (ErrorCode is null || ErrorExplanation.Code != ErrorCode)) ||
            (Status == "completed" && Rules.NotPerformed.Any(item => item.Reason != MotivoNaoRealizada.Desativada)) ||
            FindingCounts.Erro + FindingCounts.Alerta + FindingCounts.Informativo != Findings.Length)
        { throw new JsonException("Invalid analysis envelope."); }
    }
}

internal sealed record DocumentoAnalisado(string Encoding, string Sha256, long BytesRead, int PhysicalLineCount, string? DeclaredLayoutCode,
    DateOnly? PeriodFrom, DateOnly? PeriodThrough, PerfilLeiaute? LayoutProfile);

internal sealed record PerfilLeiaute(string DocumentType, string KnowledgeLayoutVersion, string ApprovalReference);

internal sealed record RegrasExecutadas(string CatalogVersion, string[] Executed, RegraNaoRealizada[] NotPerformed);

internal sealed record ContagemOcorrencias(int Erro, int Alerta, int Informativo)
{
    public static ContagemOcorrencias De(IReadOnlyCollection<Ocorrencia> ocorrencias) => new(
        ocorrencias.Count(item => item.Severity == Severidade.Erro), ocorrencias.Count(item => item.Severity == Severidade.Alerta),
        ocorrencias.Count(item => item.Severity == Severidade.Informativo));
}

// JSON gerado pelo modelo (resumo-v1); sem campos operacionais. Conferido por ResumoValidator.
internal sealed record ResumoDraft(string Text, ResumoDestaque[] Highlights, string[] Limitations);
internal sealed record ResumoDestaque(string RuleCode, int[] LineNumbers);

internal static class ResumoValidator
{
    /// <summary>Aceita o resumo só se citar regras/linhas existentes nas ocorrências, sem campos extras ou duplicados.</summary>
    public static ResumoDraft Read(string json, IReadOnlyCollection<Ocorrencia> ocorrencias)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object) { throw new JsonException(); }
            var resumo = JsonSerializer.Deserialize<ResumoDraft>(json, AnalysisJson.Options) ?? throw new JsonException();
            var linhasPorRegra = ocorrencias.GroupBy(item => item.RuleCode)
                .ToDictionary(grupo => grupo.Key, grupo => grupo.Where(item => item.LineNumber.HasValue).Select(item => item.LineNumber!.Value).ToHashSet());
            if (string.IsNullOrWhiteSpace(resumo.Text) || resumo.Limitations.Any(string.IsNullOrWhiteSpace) ||
                resumo.Highlights.Select(item => item.RuleCode).Distinct(StringComparer.Ordinal).Count() != resumo.Highlights.Length ||
                resumo.Highlights.Any(item => !linhasPorRegra.TryGetValue(item.RuleCode, out var linhas) ||
                    item.LineNumbers.Distinct().Count() != item.LineNumbers.Length || item.LineNumbers.Any(linha => !linhas.Contains(linha))))
            { throw new JsonException(); }
            return resumo;
        }
        catch (JsonException) { throw new Analise.AnalysisException(Infrastructure.Consumption.MeasuredLlm.OutputInvalid); }
    }

    private static readonly HashSet<string> CamposIdentificacao = new(StringComparer.Ordinal)
    {
        "CNPJ", "CPF", "NOME", "END", "NUM", "COMPL", "BAIRRO", "FONE", "FAX", "EMAIL", "IE", "IM", "CRC", "CEP", "SUFRAMA",
        "CHV_NFE", "COD_PART", "NOME_CTA", "DESCR_ITEM", "DESCR_COMPL", "NUM_REC_ANTERIOR", "CNPJ_EST"
    };

    /// <summary>Dados enviados ao modelo: ocorrências (identificação mascarada), contagens e regras não realizadas; nunca o arquivo.</summary>
    public static string Payload(IReadOnlyList<Ocorrencia> ocorrencias, RegrasExecutadas regras, PerfilLeiaute? perfil, int maximo)
    {
        var selecionadas = ocorrencias.OrderBy(item => item.Severity switch { Severidade.Erro => 0, Severidade.Alerta => 1, _ => 2 })
            .ThenBy(item => item.LineNumber).Take(maximo)
            .Select(item => CamposIdentificacao.Contains(item.Field ?? "")
                ? item with { Expected = item.Expected is null ? null : "[omitido]", Found = item.Found is null ? null : "[omitido]" } : item)
            .Select(item => new { item.RuleCode, item.Severity, item.Category, item.Message, item.LineNumber, item.Record, item.Field, item.Expected, item.Found })
            .ToArray();
        return JsonSerializer.Serialize(new
        {
            perfil = perfil is null ? null : new { perfil.DocumentType, perfil.KnowledgeLayoutVersion },
            catalogo = regras.CatalogVersion,
            contagens = ContagemOcorrencias.De(ocorrencias.ToArray()),
            ocorrenciasEnviadas = selecionadas.Length,
            ocorrenciasTotais = ocorrencias.Count,
            ocorrencias = selecionadas,
            regrasNaoRealizadas = regras.NotPerformed
        }, AnalysisJson.Options);
    }
}
