namespace Api.Agente.Domain.Validacao;

/// <summary>Severidade da regra: erro descumpre o leiaute/guia; alerta é inconsistência provável ou verificação sem fonte normativa.</summary>
internal static class Severidade
{
    public const string Erro = "erro";
    public const string Alerta = "alerta";
    public const string Informativo = "informativo";
    public static bool Valida(string valor) => valor is Erro or Alerta or Informativo;
}

internal static class Categoria
{
    public const string Estrutural = "estrutural";
    public const string Cadastral = "cadastral";
    public const string Calculo = "calculo";
    public const string Apuracao = "apuracao";
    public const string Cruzamento = "cruzamento";
    public static bool Valida(string valor) => valor is Estrutural or Cadastral or Calculo or Apuracao or Cruzamento;
}

/// <summary>Motivos de regra não realizada; nenhuma delas conta como aprovada.</summary>
internal static class MotivoNaoRealizada
{
    public const string Desativada = "RULE_DISABLED";
    public const string DependenciaFalhou = "DEPENDENCY_FAILED";
    public const string EsquemaIndisponivel = "RECORD_SCHEMA_UNAVAILABLE";
    public const string ForaDoEscopo = "OUT_OF_SCOPE";
}

/// <summary>Definição imutável de uma regra do catálogo (código estável, versão, severidade, categoria e fonte).</summary>
internal sealed record RegraDefinicao(string Codigo, int Versao, string Severidade, string Categoria, string Fonte, string[] Dependencias)
{
    public void Validar()
    {
        if (!Codigo.StartsWith("EFD.", StringComparison.Ordinal) || Versao < 1 || !Validacao.Severidade.Valida(Severidade) ||
            !Validacao.Categoria.Valida(Categoria) || string.IsNullOrWhiteSpace(Fonte) || Dependencias.Contains(Codigo, StringComparer.Ordinal))
        {
            throw new InvalidOperationException("Regra inválida no catálogo: " + Codigo);
        }
    }
}

/// <summary>Resultado negativo de uma regra numa localização do arquivo.</summary>
internal sealed record Ocorrencia(string RuleCode, int RuleVersion, string Severity, string Category, string Message,
    int? LineNumber, string? Record, string? Field, string? Expected, string? Found, string Source);

internal sealed record RegraNaoRealizada(string RuleCode, string Reason, string[] Records);

/// <summary>Saída de uma regra: ocorrências e, quando parte dos registros não pôde ser verificada, o motivo e os registros.</summary>
internal sealed record ResultadoRegra(IReadOnlyList<Ocorrencia> Ocorrencias, RegraNaoRealizada? Parcial = null)
{
    public static ResultadoRegra Sem { get; } = new([]);
}

/// <summary>Resultado consolidado do catálogo para um arquivo.</summary>
internal sealed record ResultadoValidacao(string CatalogVersion, string[] Executed, RegraNaoRealizada[] NotPerformed,
    Ocorrencia[] Findings, bool FindingsTruncated)
{
    public bool Falhou(string codigo) => Findings.Any(item => item.RuleCode == codigo && item.Severity == Severidade.Erro);
    public bool Realizou(string codigo) => Executed.Contains(codigo, StringComparer.Ordinal);
}
