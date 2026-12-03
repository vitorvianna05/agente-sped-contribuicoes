using System.Text.Json;
using System.Text.Json.Serialization;

namespace Api.Agente.Validacao.Leiaute;

/// <summary>Esquema versionado de registros/campos do leiaute (Validacao/Leiaute/*.json), carregado e verificado uma vez.</summary>
internal sealed class EsquemaLeiaute
{
    private const string Recurso = "Api.Agente.Leiaute.EfdContribuicoes006";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly Lazy<EsquemaLeiaute> Padrao = new(() => Carregar(Recurso));

    [JsonConstructor]
    public EsquemaLeiaute(string versao, string codVer, string fonte, string[] blocos, Dictionary<string, RegistroEsquema> registros)
    {
        Versao = versao; CodVer = codVer; Fonte = fonte; Blocos = blocos; Registros = registros;
    }

    public string Versao { get; }
    public string CodVer { get; }
    public string Fonte { get; }
    public string[] Blocos { get; }
    public Dictionary<string, RegistroEsquema> Registros { get; }

    public static EsquemaLeiaute Efd006 => Padrao.Value;

    public RegistroEsquema? Registro(string codigo) => Registros.GetValueOrDefault(codigo);

    /// <summary>Posição (1 = REG) do campo no registro; exceção se o campo não existe no esquema.</summary>
    public int Posicao(string registro, string campo)
    {
        var campos = Registros[registro].Campos;
        for (var indice = 0; indice < campos.Length; indice++)
        {
            if (campos[indice].Nome == campo) { return indice + 1; }
        }
        throw new InvalidOperationException($"Campo {campo} inexistente no esquema do registro {registro}.");
    }

    public int OrdemDoBloco(string registro) => Array.IndexOf(Blocos, registro[..1]);

    internal static EsquemaLeiaute Carregar(string recurso)
    {
        using var stream = typeof(EsquemaLeiaute).Assembly.GetManifestResourceStream(recurso)
            ?? throw new InvalidOperationException("Esquema de leiaute ausente: " + recurso);
        var esquema = JsonSerializer.Deserialize<EsquemaLeiaute>(stream, Json)
            ?? throw new InvalidOperationException("Esquema de leiaute vazio.");
        esquema.Verificar();
        return esquema;
    }

    private void Verificar()
    {
        if (string.IsNullOrWhiteSpace(Versao) || CodVer.Length != 3 || string.IsNullOrWhiteSpace(Fonte) || Blocos.Length == 0)
        { throw new InvalidOperationException("Cabeçalho do esquema de leiaute inválido."); }
        foreach (var (codigo, registro) in Registros)
        {
            var nomes = registro.Campos.Select(campo => campo.Nome).ToArray();
            if (codigo.Length != 4 || !Blocos.Contains(codigo[..1]) || nomes.Length == 0 || nomes[0] != "REG" ||
                nomes.Distinct(StringComparer.Ordinal).Count() != nomes.Length || string.IsNullOrWhiteSpace(registro.Fonte) ||
                registro.Nivel < 0 || (registro.Pai is not null && (!Registros.TryGetValue(registro.Pai, out var pai) || pai.Nivel >= registro.Nivel)) ||
                registro.Campos.Any(campo => campo.Tipo is not ("C" or "N" or "D") || campo.Decimais < 0 || campo.TamanhoFixo is <= 0))
            {
                throw new InvalidOperationException("Registro inválido no esquema de leiaute: " + codigo);
            }
        }
    }
}

internal sealed record RegistroEsquema(int Nivel, string? Pai, string Fonte, CampoEsquema[] Campos);

/// <summary>Campo: tipo C (caractere), N (numérico, vírgula decimal) ou D (data DDMMAAAA); tamanho só quando fixo.</summary>
internal sealed record CampoEsquema(string Nome, string Tipo, bool Obrigatorio, int Decimais = 0, int? TamanhoFixo = null, string[]? Dominio = null);
