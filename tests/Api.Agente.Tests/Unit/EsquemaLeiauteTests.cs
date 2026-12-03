using Api.Agente.Validacao.Leiaute;

namespace Api.Agente.Tests.Unit;

/// <summary>AG016: esquema efd-006-v1 carregado do recurso embutido e coerente com o guia 1.35.</summary>
public sealed class EsquemaLeiauteTests
{
    /// <summary>Registros do escopo inicial com a quantidade de campos do leiaute (REG incluído).</summary>
    [Theory, Trait("Category", "Unit")]
    [InlineData("0000", 14)]
    [InlineData("0110", 5)]
    [InlineData("0150", 13)]
    [InlineData("0200", 12)]
    [InlineData("C100", 29)]
    [InlineData("C170", 37)]
    [InlineData("M100", 15)]
    [InlineData("M105", 10)]
    [InlineData("M200", 13)]
    [InlineData("M205", 4)]
    [InlineData("M210", 16)]
    [InlineData("M610", 16)]
    [InlineData("9900", 3)]
    public void RegistrosTemAQuantidadeDeCamposDoLeiaute(string registro, int campos) =>
        Assert.Equal(campos, EsquemaLeiaute.Efd006.Registro(registro)!.Campos.Length);

    /// <summary>Todo bloco tem abertura e encerramento; pai é sempre de nível imediatamente superior.</summary>
    [Fact, Trait("Category", "Unit")]
    public void EsquemaEhConsistente()
    {
        var esquema = EsquemaLeiaute.Efd006;
        Assert.Equal("efd-006-v1", esquema.Versao);
        Assert.Equal("006", esquema.CodVer);
        Assert.Equal(43, esquema.Registros.Count);
        Assert.All(esquema.Blocos, bloco => Assert.NotNull(esquema.Registro(bloco + "001")));
        Assert.All(esquema.Registros.Values.Where(registro => registro.Pai is not null),
            registro => Assert.Equal(registro.Nivel - 1, esquema.Registro(registro.Pai!)!.Nivel));
        Assert.Equal(1, esquema.Posicao("0000", "REG"));
        Assert.Equal(6, esquema.Posicao("0000", "DT_INI"));
        Assert.Equal(30, esquema.Posicao("C170", "VL_PIS"));
        Assert.Throws<InvalidOperationException>(() => esquema.Posicao("0000", "INEXISTENTE"));
        Assert.Contains("p.66", esquema.Registro("0000")!.Fonte, StringComparison.Ordinal);
    }
}
