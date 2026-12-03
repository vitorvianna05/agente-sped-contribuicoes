using System.Text;
using Api.Agente.Domain.Validacao;
using Api.Agente.Tests.Fixtures;
using Api.Agente.Validacao;
using Api.Agente.Validacao.Leiaute;
using Api.Agente.Validacao.Regras;
using Microsoft.Extensions.Options;

namespace Api.Agente.Tests.Unit;

/// <summary>AG018/AG019: exemplo íntegro sem ocorrências e uma variante com erro por regra do catálogo.</summary>
public sealed class RegrasCatalogoTests
{
    /// <summary>SC-AN-001: o arquivo sintético do guia 1.35 passa por todas as regras, sem erro nem alerta.</summary>
    [Fact, Trait("Category", "Unit")]
    public async Task ExemploIntegroNaoGeraOcorrencias()
    {
        var resultado = await Validar(AnalysisFixtures.Sample);
        Assert.Empty(resultado.Findings);
        Assert.Empty(resultado.NotPerformed);
        Assert.Equal(39, resultado.Executed.Length);
    }

    /// <summary>
    /// 0150 repetido (mesmo COD_PART no mesmo 0140 ou em outro estabelecimento) não derruba a análise; DOC.004 usa o
    /// participante do estabelecimento do C010 e não acusa a chave correta.
    /// </summary>
    [Theory, Trait("Category", "Unit")]
    [InlineData("|0150|FOR001|FORNECEDOR SINTETICO LTDA|01058|96007788000137|||3550308||RUA DO ESTOQUE|300||BRAS|")]
    [InlineData("|0140||FILIAL SINTETICA|98001234000239|SP||3550308|||\r\n|0150|FOR001|OUTRO FORNECEDOR|01058|11222333000181|||3550308||RUA|1||CENTRO|")]
    public async Task ParticipanteRepetidoNaoQuebraChaveNfe(string inserir)
    {
        var linhas = Encoding.Latin1.GetString(AnalysisFixtures.Sample).Split("\r\n").ToList();
        linhas.Insert(linhas.FindIndex(linha => linha.StartsWith("|0150|FOR001|", StringComparison.Ordinal)) + 1, inserir);
        var resultado = await Validar(Encoding.Latin1.GetBytes(string.Join("\r\n", linhas)));
        Assert.Contains("EFD.DOC.004", resultado.Executed);
        Assert.DoesNotContain(resultado.Findings, item => item.RuleCode == "EFD.DOC.004");
    }

    /// <summary>Cada variante produz ocorrência da regra-alvo, com a severidade do catálogo.</summary>
    [Theory, Trait("Category", "Unit")]
    [InlineData("0000:COD_VER=005", "EFD.0000.001")]
    [InlineData("0000:DT_INI=02012024", "EFD.0000.002")]
    [InlineData("0000:CNPJ=98001234000159", "EFD.0000.003")]
    [InlineData("C001:IND_MOV=1", "EFD.BLC.003")]
    [InlineData("C990:QTD_LIN_C=8", "EFD.BLC.004")]
    [InlineData("9900#15:QTD_REG_BLC=3", "EFD.TOT.002")]
    [InlineData("9990:QTD_LIN_9=45", "EFD.TOT.003")]
    [InlineData("9999:QTD_LIN=88", "EFD.TOT.004")]
    [InlineData("0150:NOME=", "EFD.CMP.002")]
    [InlineData("C100:DT_DOC=32012024", "EFD.CMP.003")]
    [InlineData("0110:COD_INC_TRIB=7", "EFD.CMP.004")]
    [InlineData("0150#2:CNPJ=96007788000136", "EFD.CAD.001")]
    [InlineData("C100:COD_PART=CLI999", "EFD.CAD.002")]
    [InlineData("C170:COD_ITEM=PROD999", "EFD.CAD.003")]
    [InlineData("C170:COD_CTA=9.9.99", "EFD.CAD.004")]
    [InlineData("C010:CNPJ=97005566000148", "EFD.CAD.005")]
    [InlineData("C170:VL_PIS=160,00", "EFD.DOC.001")]
    [InlineData("C100:VL_PIS=160,00", "EFD.DOC.002")]
    [InlineData("C170:ALIQ_PIS=1,0000;C170:VL_PIS=100,00;C100:VL_PIS=100,00", "EFD.DOC.003")]
    [InlineData("C100:CHV_NFE=35240198001234000158550010000010011100100019", "EFD.DOC.004")]
    [InlineData("M100:SLD_CRED=1,00", "EFD.APU.001")]
    [InlineData("M105:VL_BC_PIS=4000,00", "EFD.APU.002")]
    [InlineData("M210:VL_CONT_PER=100,00", "EFD.APU.003")]
    [InlineData("M200:VL_TOT_CONT_NC_PER=100,00", "EFD.APU.004")]
    [InlineData("M200:VL_CONT_NC_REC=80,00", "EFD.APU.005")]
    [InlineData("M205:VL_DEBITO=80,00", "EFD.APU.006")]
    [InlineData("C170:VL_BC_PIS=9000,00;C170:VL_PIS=148,50", "EFD.CRZ.001")]
    [InlineData("C170#2:VL_BC_PIS=4000,00;C170#2:VL_PIS=66,00", "EFD.CRZ.002")]
    [InlineData("0110:COD_INC_TRIB=2", "EFD.CRZ.003")]
    public async Task VarianteGeraOcorrenciaDaRegra(string alteracao, string regra)
    {
        var resultado = await Validar(AnalysisFixtures.Mutate(alteracao));
        Assert.Contains(resultado.Findings, item => item.RuleCode == regra);
        var ocorrencia = resultado.Findings.First(item => item.RuleCode == regra);
        var definicao = CatalogoRegras.Todas().Single(item => item.Definicao.Codigo == regra).Definicao;
        Assert.Equal((definicao.Severidade, definicao.Categoria, definicao.Fonte), (ocorrencia.Severity, ocorrencia.Category, ocorrencia.Source));
    }

    /// <summary>Envelope e linhas: CRLF, delimitadores, bloco inexistente, hierarquia e contagem de campos.</summary>
    [Theory, Trait("Category", "Unit")]
    [InlineData("crlf", "EFD.ARQ.002")]
    [InlineData("delimitador", "EFD.ARQ.003")]
    [InlineData("sem9999", "EFD.ARQ.004")]
    [InlineData("bloco", "EFD.ARQ.005")]
    [InlineData("hierarquia", "EFD.BLC.005")]
    [InlineData("campos", "EFD.CMP.001")]
    public async Task VariantesDeLinhaSaoDetectadas(string variante, string regra)
    {
        var linhas = Encoding.Latin1.GetString(AnalysisFixtures.Sample).Split("\r\n").ToList();
        var indice = linhas.FindIndex(linha => linha.StartsWith("|C170|", StringComparison.Ordinal));
        switch (variante)
        {
            case "crlf": linhas[2] += "\n" + linhas[3]; linhas.RemoveAt(3); break;
            case "delimitador": linhas[2] = linhas[2].TrimEnd('|'); break;
            case "sem9999": linhas.RemoveAt(linhas.Count - 2); break;
            case "bloco": linhas.Insert(linhas.Count - 2, "|X100|1|"); break;
            case "hierarquia": (linhas[indice], linhas[indice - 1]) = (linhas[indice - 1], linhas[indice]); break;
            case "campos": linhas[linhas.FindIndex(linha => linha.StartsWith("|0190|", StringComparison.Ordinal))] += "extra|"; break;
        }
        var resultado = await Validar(Encoding.Latin1.GetBytes(string.Join("\r\n", linhas)));
        Assert.Contains(resultado.Findings, item => item.RuleCode == regra);
    }

    /// <summary>CNPJ (inclusive alfanumérico), CPF e chave de NF-e com dígitos verificadores calculados.</summary>
    [Fact, Trait("Category", "Unit")]
    public void DigitosVerificadores()
    {
        Assert.True(DigitoVerificador.Cnpj("98001234000158"));
        Assert.False(DigitoVerificador.Cnpj("98001234000159"));
        Assert.True(DigitoVerificador.Cnpj("12ABC34501DE35"));
        Assert.False(DigitoVerificador.Cnpj("11111111111111"));
        Assert.True(DigitoVerificador.Cpf("12345678909"));
        Assert.False(DigitoVerificador.Cpf("12345678900"));
        Assert.True(DigitoVerificador.ChaveNfe("35240198001234000158550010000010011100100018"));
        Assert.False(DigitoVerificador.ChaveNfe("35240198001234000158550010000010011100100019"));
    }

    internal static async Task<ResultadoValidacao> Validar(byte[] bytes)
    {
        await using var stream = new MemoryStream(bytes);
        var documento = await SpedParserTests.Create(records: 1000, fields: 64).ReadAsync(stream, TestContext.Current.CancellationToken);
        var contexto = new ContextoValidacao(documento, EsquemaLeiaute.Efd006, AnalysisFixtures.Layouts.Profiles.Select(perfil => perfil.ToDomain()).ToArray());
        return new MotorDeRegras(CatalogoRegras.Todas(), Options.Create(new ValidacaoOptions())).Executar(contexto);
    }
}
