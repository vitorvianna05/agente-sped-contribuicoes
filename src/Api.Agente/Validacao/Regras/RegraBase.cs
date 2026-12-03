using Api.Agente.Domain;
using Api.Agente.Domain.Validacao;

namespace Api.Agente.Validacao.Regras;

/// <summary>Base das regras do catálogo: definição v1 e criação padronizada de ocorrências.</summary>
internal abstract class RegraBase(string codigo, string severidade, string categoria, string fonte, params string[] dependencias) : IRegraValidacao
{
    public RegraDefinicao Definicao { get; } = new(codigo, 1, severidade, categoria, fonte, dependencias);

    public abstract ResultadoRegra Executar(ContextoValidacao contexto);

    protected Ocorrencia Nova(string mensagem, SpedRecord? registro = null, string? campo = null, string? esperado = null,
        string? encontrado = null, int? linha = null) =>
        new(Definicao.Codigo, Definicao.Versao, Definicao.Severidade, Definicao.Categoria, mensagem,
            linha ?? registro?.LineNumber, registro?.Code, campo, esperado, encontrado, Definicao.Fonte);

    protected static ResultadoRegra Resultado(IEnumerable<Ocorrencia> ocorrencias, RegraNaoRealizada? parcial = null) =>
        new(ocorrencias.ToArray(), parcial);
}

/// <summary>Fontes do Guia Prático 1.35 (SHA-256 60eace45…); "a confirmar" segue o catálogo até a localização da página.</summary>
internal static class Fontes
{
    private const string Guia = "Guia Prático EFD-Contribuições 1.35";
    public const string Arquivo = Guia + ", Características do arquivo, p.33–34";
    public const string Registro0000 = Guia + ", Registro 0000, p.66–67";
    public const string Registro9999 = Guia + ", Registro 9999, p.416";
    public const string Esquema = "Esquema de leiaute efd-006-v1 (" + Guia + ")";
    public static string Registro(string codigo) => $"{Guia}, Registro {codigo} (página a confirmar)";
}

/// <summary>Dígitos verificadores de documentos (CNPJ inclusive alfanumérico, CPF e chave de NF-e).</summary>
internal static class DigitoVerificador
{
    public static bool Cnpj(string? valor)
    {
        if (valor is null || valor.Length != 14 || !valor[12..].All(char.IsAsciiDigit) ||
            !valor[..12].All(caractere => char.IsAsciiDigit(caractere) || caractere is >= 'A' and <= 'Z') || valor.Distinct().Count() == 1)
        { return false; }
        // Valor de cada caractere = código ASCII − 48 (vale para dígitos e para o CNPJ alfanumérico).
        int Digito(int tamanho)
        {
            var soma = 0;
            for (var posicao = 0; posicao < tamanho; posicao++) { soma += (valor[posicao] - 48) * (((tamanho - posicao - 1) % 8) + 2); }
            var resto = soma % 11;
            return resto < 2 ? 0 : 11 - resto;
        }
        return Digito(12) == valor[12] - 48 && Digito(13) == valor[13] - 48;
    }

    public static bool Cpf(string? valor)
    {
        if (valor is null || valor.Length != 11 || !valor.All(char.IsAsciiDigit) || valor.Distinct().Count() == 1) { return false; }
        int Digito(int tamanho)
        {
            var soma = 0;
            for (var posicao = 0; posicao < tamanho; posicao++) { soma += (valor[posicao] - 48) * (tamanho + 1 - posicao); }
            var resto = soma * 10 % 11;
            return resto == 10 ? 0 : resto;
        }
        return Digito(9) == valor[9] - 48 && Digito(10) == valor[10] - 48;
    }

    public static bool ChaveNfe(string? valor)
    {
        if (valor is null || valor.Length != 44 || !valor.All(char.IsAsciiDigit)) { return false; }
        var soma = 0;
        for (var posicao = 0; posicao < 43; posicao++) { soma += (valor[42 - posicao] - 48) * ((posicao % 8) + 2); }
        var resto = soma % 11;
        return (resto < 2 ? 0 : 11 - resto) == valor[43] - 48;
    }
}
