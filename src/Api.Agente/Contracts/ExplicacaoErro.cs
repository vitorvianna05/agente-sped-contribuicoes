using System.Text.Json;
using Api.Agente.Domain.Validacao;

namespace Api.Agente.Contracts;

/// <summary>
/// Explicação estruturada de um erro (ADR 0006): mesmo formato no envelope de negócio e no ProblemDetails.
/// Origem "llm" quando o gerador explicou e a saída foi validada; "system" quando veio do catálogo determinístico.
/// </summary>
internal sealed record ErrorExplanation(string Code, string Summary, string ProbableCause, string Impact, string[] Steps, string Origin)
{
    public const string OrigemLlm = "llm";
    public const string OrigemSistema = "system";
}

// JSON gerado pelo modelo (erro-v1). Código e origem são atribuídos pelo sistema.
internal sealed record ExplicacaoDraft(string Summary, string ProbableCause, string Impact, string[] Steps);

internal static class ExplicacaoValidator
{
    private const int MaxTexto = 800;

    /// <summary>Estrutura estrita, textos não vazios e limitados, de 1 a 6 passos; nada de campos extras.</summary>
    public static ExplicacaoDraft Read(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object) { throw new JsonException(); }
            var rascunho = JsonSerializer.Deserialize<ExplicacaoDraft>(json, AnalysisJson.Options) ?? throw new JsonException();
            string[] textos = [rascunho.Summary, rascunho.ProbableCause, rascunho.Impact, .. rascunho.Steps];
            if (rascunho.Steps.Length is < 1 or > 6 || textos.Any(texto => string.IsNullOrWhiteSpace(texto) || texto.Length > MaxTexto))
            { throw new JsonException(); }
            return rascunho;
        }
        catch (JsonException) { throw new Analise.AnalysisException(Infrastructure.Consumption.MeasuredLlm.OutputInvalid); }
    }

    /// <summary>Dados ao modelo: operação, status, código, explicação de base do catálogo e ocorrências mascaradas; nunca o arquivo ou a exceção.</summary>
    public static string Payload(string operacao, string status, ErrorExplanation basica, IReadOnlyList<Ocorrencia> ocorrencias, int? linha, int maximo) =>
        JsonSerializer.Serialize(new
        {
            operacao,
            status,
            codigo = basica.Code,
            linha,
            referencia = new { basica.Summary, basica.ProbableCause, basica.Impact, basica.Steps },
            ocorrencias = ocorrencias.OrderBy(item => item.Severity == Severidade.Erro ? 0 : 1).ThenBy(item => item.LineNumber).Take(maximo)
                .Select(item => new { item.RuleCode, item.Severity, item.Message, item.LineNumber, item.Record, item.Field })
        }, AnalysisJson.Options);
}
