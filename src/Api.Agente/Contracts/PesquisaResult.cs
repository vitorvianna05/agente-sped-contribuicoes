using System.Text.Json;
using Api.Agente.Mcp.Contracts;

namespace Api.Agente.Contracts;

/// <summary>Pergunta da pesquisa (contracts/pesquisa.md). Contexto documental opcional: ambos ou nenhum.</summary>
internal sealed record PesquisaRequest(string Pergunta, string? TipoDocumento = null, string? VersaoLayout = null);

/// <summary>Envelope da pesquisa, contrato 1.1. Citações montadas pelo sistema a partir das evidências resolvidas.</summary>
internal sealed record PesquisaResult(string ContractVersion, Guid ExecutionId, string CorrelationId, string Status, string? ErrorCode,
    ContextoPesquisa? Context, string? Answer, Citacao[] Citations, string[] Limitations, KnowledgeTrace[] KnowledgeCalls,
    ErrorExplanation? ErrorExplanation)
{
    public const string Versao = "1.1";
    /// <summary>Código da explicação quando no_evidence não tem errorCode.</summary>
    public const string SemEvidencia = "NO_EVIDENCE";

    public void Validate()
    {
        if (ContractVersion != Versao || ExecutionId == Guid.Empty || string.IsNullOrWhiteSpace(CorrelationId) || Limitations.Length == 0 ||
            Status is not ("answered" or "no_evidence" or "failed" or "invalid_context") ||
            (Status == "answered") != (Answer is not null) || (Status == "answered" && Citations.Length == 0) ||
            (Status is "failed" or "invalid_context" && Citations.Length != 0) ||
            (Status != "answered") != (ErrorExplanation is not null) ||
            (ErrorExplanation is not null && ErrorExplanation.Code != (ErrorCode ?? SemEvidencia)))
        { throw new JsonException("Invalid search envelope."); }
    }
}

internal sealed record ContextoPesquisa(string TipoDocumento, string VersaoLayout);

internal sealed record Citacao(Guid ReferenceId, string Issuer, string OfficialIdentifier, string OfficialVersion, int[] PhysicalPages,
    string? Section, string Text, double? Score)
{
    public static Citacao De(KnowledgeEvidence evidencia) => new(evidencia.ReferenceId, evidencia.Issuer, evidencia.OfficialIdentifier,
        evidencia.OfficialVersion, evidencia.Location.PhysicalPages, evidencia.Location.Section, evidencia.Text, evidencia.Score);
}

internal sealed record KnowledgeTrace(string Operation, string RemoteCorrelationId, string Status, Guid[] ReferenceIds);

// JSON gerado pelo modelo (resposta-v1). Conferido por RespostaValidator.
internal sealed record RespostaDraft(string Resposta, Guid[] Citacoes, bool EvidenciaInsuficiente, string[] Limitacoes);

internal static class RespostaValidator
{
    /// <summary>Citações únicas e presentes no contexto resolvido; resposta suficiente exige ao menos uma citação.</summary>
    public static RespostaDraft Read(string json, IReadOnlyCollection<KnowledgeEvidence> evidencias)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object) { throw new JsonException(); }
            var resposta = JsonSerializer.Deserialize<RespostaDraft>(json, AnalysisJson.Options) ?? throw new JsonException();
            if (string.IsNullOrWhiteSpace(resposta.Resposta) || resposta.Limitacoes.Any(string.IsNullOrWhiteSpace) ||
                resposta.Citacoes.Distinct().Count() != resposta.Citacoes.Length ||
                resposta.Citacoes.Any(id => id == Guid.Empty || evidencias.All(evidencia => evidencia.ReferenceId != id)) ||
                (!resposta.EvidenciaInsuficiente && resposta.Citacoes.Length == 0))
            { throw new JsonException(); }
            return resposta;
        }
        catch (JsonException) { throw new Analise.AnalysisException(Infrastructure.Consumption.MeasuredLlm.OutputInvalid); }
    }

    /// <summary>Pergunta e trechos como dados delimitados; o modelo só vê ID, página, seção e texto.</summary>
    public static string Payload(string pergunta, IEnumerable<KnowledgeEvidence> evidencias) => JsonSerializer.Serialize(new
    {
        pergunta,
        trechos = evidencias.Select(evidencia => new
        {
            evidencia.ReferenceId,
            paginas = evidencia.Location.PhysicalPages,
            secao = evidencia.Location.Section,
            texto = evidencia.Text
        })
    }, AnalysisJson.Options);
}
