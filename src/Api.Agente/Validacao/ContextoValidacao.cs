using System.Globalization;
using System.Text.RegularExpressions;
using Api.Agente.Domain;
using Api.Agente.Validacao.Leiaute;

namespace Api.Agente.Validacao;

/// <summary>Documento lido + esquema + perfis, com acessos por nome de campo e hierarquia, compartilhados pelas regras.</summary>
internal sealed partial class ContextoValidacao
{
    private readonly ILookup<string, SpedRecord> porCodigo;
    private readonly Dictionary<SpedRecord, int> indice = new(ReferenceEqualityComparer.Instance);
    private readonly int?[] pai;
    private readonly Dictionary<int, List<int>> filhos = [];

    public ContextoValidacao(SpedDocument documento, EsquemaLeiaute esquema, LayoutApplicability[] perfis)
    {
        Documento = documento;
        Esquema = esquema;
        Perfis = perfis;
        porCodigo = documento.Records.ToLookup(registro => registro.Code, StringComparer.Ordinal);
        pai = new int?[documento.Records.Length];
        // Pai observado = último registro do nível imediatamente superior (o leiaute é hierárquico por nível).
        var ultimoPorNivel = new int?[16];
        for (var posicao = 0; posicao < documento.Records.Length; posicao++)
        {
            indice[documento.Records[posicao]] = posicao;
            var esquemaRegistro = esquema.Registro(documento.Records[posicao].Code);
            if (esquemaRegistro is null || esquemaRegistro.Nivel >= ultimoPorNivel.Length) { continue; }
            var nivel = esquemaRegistro.Nivel;
            if (nivel > 0 && ultimoPorNivel[nivel - 1] is { } superior)
            {
                pai[posicao] = superior;
                if (!filhos.TryGetValue(superior, out var lista)) { filhos[superior] = lista = []; }
                lista.Add(posicao);
            }
            ultimoPorNivel[nivel] = posicao;
            for (var abaixo = nivel + 1; abaixo < ultimoPorNivel.Length; abaixo++) { ultimoPorNivel[abaixo] = null; }
        }
    }

    public SpedDocument Documento { get; }
    public EsquemaLeiaute Esquema { get; }
    public LayoutApplicability[] Perfis { get; }

    /// <summary>Perfil aplicável definido pela regra EFD.0000.001; nulo quando não suportado.</summary>
    public LayoutApplicability? PerfilAplicavel { get; set; }
    public DateOnly? Inicio { get; set; }
    public DateOnly? Fim { get; set; }

    public IEnumerable<SpedRecord> Registros(string codigo) => porCodigo[codigo];

    public bool TemEsquema(SpedRecord registro) => Esquema.Registro(registro.Code) is not null;

    /// <summary>Valor do campo pelo nome do esquema; nulo se o registro não tem o campo (contagem divergente).</summary>
    public string? Campo(SpedRecord registro, string campo)
    {
        var posicao = Esquema.Posicao(registro.Code, campo);
        return posicao == 1 ? registro.Code : posicao - 2 < registro.Fields.Length ? registro.Fields[posicao - 2] : null;
    }

    public decimal? Valor(SpedRecord registro, string campo) => Numero.Ler(Campo(registro, campo));

    /// <summary>Registro pai observado no arquivo, ou nulo.</summary>
    public SpedRecord? Pai(SpedRecord registro) =>
        indice.TryGetValue(registro, out var posicao) && pai[posicao] is { } superior ? Documento.Records[superior] : null;

    /// <summary>Filhos diretos com o código informado, na ordem do arquivo.</summary>
    public IEnumerable<SpedRecord> Filhos(SpedRecord registro, string codigoFilho) =>
        indice.TryGetValue(registro, out var posicao) && filhos.TryGetValue(posicao, out var lista)
            ? lista.Select(item => Documento.Records[item]).Where(item => item.Code == codigoFilho)
            : [];

    /// <summary>Bloco sem dados (X001 com IND_MOV=1).</summary>
    public bool BlocoSemDados(string bloco) => Registros(bloco + "001").Any(registro => Campo(registro, "IND_MOV") == "1");

    [GeneratedRegex(@"^-?\d+(,\d+)?$")]
    private static partial Regex NumeroSped();

    internal static class Numero
    {
        /// <summary>Numérico SPED (vírgula decimal, sem milhar); vazio ou inválido → nulo.</summary>
        public static decimal? Ler(string? valor) =>
            !string.IsNullOrEmpty(valor) && NumeroSped().IsMatch(valor) &&
            decimal.TryParse(valor.Replace(',', '.'), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var numero)
                ? numero : null;

        public static string Formatar(decimal valor) => valor.ToString("0.00", CultureInfo.InvariantCulture).Replace('.', ',');
    }
}
