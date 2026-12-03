using System.Text;
using Api.Agente.Analise;
using Api.Agente.Contracts;
using Api.Agente.Domain.Validacao;
using Api.Agente.Infrastructure.Consumption;
using Api.Agente.Infrastructure.Persistence;
using Api.Agente.Llm;
using Api.Agente.Tests.Fixtures;
using Api.Agente.Validacao;
using Api.Agente.Validacao.Regras;
using Microsoft.Extensions.Options;

namespace Api.Agente.Tests.Unit;

/// <summary>AG020/AG021: análise só do arquivo, status honestos e resumo que nunca altera resultados.</summary>
public sealed class AnaliseArquivoServiceTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>Exemplo íntegro: completed, sem ocorrências, resumo validado e uma tentativa medida; sem RAG.</summary>
    [Fact, Trait("Category", "Unit")]
    public async Task ExemploIntegroCompletoComResumo()
    {
        var (ledger, llm) = (new MemoryAnalysisLedger(), new FakeGeradorLlm());
        var resultado = await Analisar(AnalysisFixtures.Sample, ledger, llm);
        Assert.Equal(("completed", null), (resultado.Status, resultado.ErrorCode));
        Assert.Empty(resultado.Findings);
        Assert.NotNull(resultado.Summary);
        Assert.True(resultado.HumanReviewRequired);
        Assert.Contains("FISCAL_SUFFICIENCY_NOT_ASSESSED", resultado.Limitations);
        Assert.Equal(("EFD-Contribuicoes 006", "synthetic-layout"), ("EFD-Contribuicoes " + resultado.Document!.DeclaredLayoutCode, resultado.Document.LayoutProfile!.KnowledgeLayoutVersion));
        Assert.Equal(LlmPrompts.ResumoVersion, Assert.Single(ledger.Attempts.Values).PromptVersion);
        Assert.Equal((OperationTypes.Analise, "completed"), (ledger.Executions.Values.Single().OperationType, ledger.Executions.Values.Single().State));
        Assert.DoesNotContain("COMÉRCIO SINTÉTICO", llm.Prompts[0].Payload, StringComparison.Ordinal);
    }

    /// <summary>resumo=false não chama o LLM e mantém o resultado determinístico.</summary>
    [Fact, Trait("Category", "Unit")]
    public async Task SemResumoNaoChamaLlm()
    {
        var llm = new FakeGeradorLlm();
        var comErro = AnalysisFixtures.Mutate("M205:VL_DEBITO=80,00");
        var resultado = await Analisar(comErro, new MemoryAnalysisLedger(), llm, resumo: false);
        Assert.Equal(0, llm.Calls);
        Assert.Null(resultado.Summary);
        Assert.Equal("completed", resultado.Status);
        Assert.Equal(1, resultado.FindingCounts.Erro);
        Assert.Equal("EFD.APU.006", Assert.Single(resultado.Findings).RuleCode);
    }

    /// <summary>SC-AN-002: falha, recusa ou citação inventada do LLM só acrescentam SUMMARY_UNAVAILABLE; ocorrências idênticas.</summary>
    [Theory, Trait("Category", "Unit")]
    [InlineData("refusal", 1)]
    [InlineData("invalid", 2)]
    [InlineData("invented", 2)]
    [InlineData("timeout", 2)]
    public async Task FalhaDoResumoNaoAlteraResultados(string cenario, int chamadas)
    {
        var arquivo = AnalysisFixtures.Mutate("M205:VL_DEBITO=80,00");
        var referencia = await Analisar(arquivo, new MemoryAnalysisLedger(), new FakeGeradorLlm(), resumo: false);
        var llm = new FakeGeradorLlm(cenario);
        var resultado = await Analisar(arquivo, new MemoryAnalysisLedger(), llm);
        Assert.Equal(chamadas, llm.Calls);
        Assert.Equal(("partial", (ResumoDraft?)null), (resultado.Status, resultado.Summary));
        Assert.Contains("SUMMARY_UNAVAILABLE", resultado.Limitations);
        Assert.Equal(referencia.Findings, resultado.Findings);
    }

    /// <summary>Resumo cita só regras/linhas existentes (retry aceita a segunda resposta válida).</summary>
    [Fact, Trait("Category", "Unit")]
    public async Task ResumoCitaSoOcorrenciasExistentes()
    {
        var llm = new FakeGeradorLlm("retry");
        var resultado = await Analisar(AnalysisFixtures.Mutate("M205:VL_DEBITO=80,00"), new MemoryAnalysisLedger(), llm);
        Assert.Equal(2, llm.Calls);
        var destaque = Assert.Single(resultado.Summary!.Highlights);
        Assert.Equal("EFD.APU.006", destaque.RuleCode);
        Assert.Equal(resultado.Findings[0].LineNumber, Assert.Single(destaque.LineNumbers));
    }

    /// <summary>
    /// Envelope, COD_VER/período inválidos → failed; sem perfil → unsupported. Nunca há resumo; o LLM só explica o erro (erro-v1),
    /// e com resumo=false a explicação vem do catálogo, sem chamada.
    /// </summary>
    [Theory, Trait("Category", "Unit")]
    [InlineData("|0000|006|0|||01012020|31012020|Synthetic|\n|9999|2|\r\n", "failed", "STRUCTURAL_FAILURE")]
    [InlineData("|0000|006|0|||32012020|31012020|Synthetic|\r\n|9999|2|\r\n", "failed", "STRUCTURAL_FAILURE")]
    [InlineData("|0000|06|0|||01012020|31012020|Synthetic|\r\n|9999|2|\r\n", "failed", "STRUCTURAL_FAILURE")]
    [InlineData("|0000|006|0|||01012027|31012027|Synthetic|\r\n|9999|2|\r\n", "unsupported", "LAYOUT_NOT_SUPPORTED")]
    [InlineData("|0000|005|0|||01012020|31012020|Synthetic|\r\n|9999|2|\r\n", "unsupported", "LAYOUT_NOT_SUPPORTED")]
    public async Task ArquivoImpeditivoSoTemExplicacaoDeErro(string arquivo, string status, string codigo)
    {
        var llm = new FakeGeradorLlm();
        var ledger = new MemoryAnalysisLedger();
        var resultado = await Analisar(Encoding.Latin1.GetBytes(arquivo), ledger, llm);
        Assert.Equal((status, codigo), (resultado.Status, resultado.ErrorCode));
        Assert.Null(resultado.Summary);
        Assert.Equal((codigo, ErrorExplanation.OrigemLlm), (resultado.ErrorExplanation!.Code, resultado.ErrorExplanation.Origin));
        Assert.Equal(LlmPrompts.ErroVersion, Assert.Single(llm.Prompts).Version);
        Assert.Equal(LlmPrompts.ErroVersion, Assert.Single(ledger.Attempts.Values).PromptVersion);

        var semIa = new FakeGeradorLlm();
        var sistema = await Analisar(Encoding.Latin1.GetBytes(arquivo), new MemoryAnalysisLedger(), semIa, resumo: false);
        Assert.Equal((codigo, ErrorExplanation.OrigemSistema), (sistema.ErrorExplanation!.Code, sistema.ErrorExplanation.Origin));
        Assert.Equal(0, semIa.Calls);
    }

    /// <summary>Saída inválida ou recusa do gerador não derrubam a análise: a explicação cai para o catálogo (origem system).</summary>
    [Theory, Trait("Category", "Unit")]
    [InlineData("invalid")]
    [InlineData("refusal")]
    [InlineData("incomplete")]
    public async Task ExplicacaoSemIaUsaCatalogo(string cenario)
    {
        var resultado = await Analisar(Encoding.Latin1.GetBytes("|0000|005|0|||01012020|31012020|Synthetic|\r\n|9999|2|\r\n"), new MemoryAnalysisLedger(), new FakeGeradorLlm(cenario));
        Assert.Equal("unsupported", resultado.Status);
        Assert.Equal(CatalogoErros.Explicar("LAYOUT_NOT_SUPPORTED"), resultado.ErrorExplanation, new ExplicacaoIgual());
    }

    /// <summary>Análise sem erro não traz explicação.</summary>
    [Fact, Trait("Category", "Unit")]
    public async Task SucessoNaoTemExplicacao()
    {
        var resultado = await Analisar(Encoding.Latin1.GetBytes(AnalysisFixtures.File), new MemoryAnalysisLedger(), new FakeGeradorLlm(), resumo: false);
        Assert.Null(resultado.ErrorExplanation);
    }

    private sealed class ExplicacaoIgual : IEqualityComparer<ErrorExplanation?>
    {
        public bool Equals(ErrorExplanation? x, ErrorExplanation? y) => x is not null && y is not null && x.Code == y.Code && x.Summary == y.Summary &&
            x.ProbableCause == y.ProbableCause && x.Impact == y.Impact && x.Steps.SequenceEqual(y.Steps) && x.Origin == y.Origin;
        public int GetHashCode(ErrorExplanation? obj) => obj?.Code.GetHashCode(StringComparison.Ordinal) ?? 0;
    }

    /// <summary>Arquivo mínimo com perfil: regras de blocos falham e o restante fica não realizado (partial), nunca aprovado.</summary>
    [Fact, Trait("Category", "Unit")]
    public async Task ArquivoIncompletoNaoContaComoAprovado()
    {
        var resultado = await Analisar(Encoding.Latin1.GetBytes(AnalysisFixtures.File), new MemoryAnalysisLedger(), new FakeGeradorLlm(), resumo: false);
        Assert.Equal("partial", resultado.Status);
        Assert.Contains(resultado.Findings, item => item.RuleCode == "EFD.BLC.001");
        Assert.Contains(resultado.Rules.NotPerformed, item => item.Reason == MotivoNaoRealizada.DependenciaFalhou);
    }

    /// <summary>Limite técnico do leitor vira failed com o código do leitor, sem LLM.</summary>
    [Fact, Trait("Category", "Unit")]
    public async Task ArquivoVazioFalhaTecnicamente()
    {
        var resultado = await Analisar([], new MemoryAnalysisLedger(), new FakeGeradorLlm());
        Assert.Equal(("failed", "SPED_FILE_EMPTY", (DocumentoAnalisado?)null), (resultado.Status, resultado.ErrorCode, resultado.Document));
    }

    /// <summary>Dados enviados ao modelo mascaram identificação e não incluem o arquivo.</summary>
    [Fact, Trait("Category", "Unit")]
    public void PayloadDoResumoMascaraIdentificacao()
    {
        var ocorrencias = new[]
        {
            new Ocorrencia("EFD.0000.003", 1, Severidade.Erro, Categoria.Cadastral, "CNPJ inválido.", 1, "0000", "CNPJ", "CNPJ válido", "98001234000159", "fonte"),
            new Ocorrencia("EFD.APU.006", 1, Severidade.Erro, Categoria.Apuracao, "Soma difere.", 33, "M200", "VL_CONT_NC_REC", "82,50", "80,00", "fonte")
        };
        var payload = ResumoValidator.Payload(ocorrencias, new("efd-006-v1", [], []), null, 10);
        Assert.DoesNotContain("98001234000159", payload, StringComparison.Ordinal);
        Assert.Contains("[omitido]", payload, StringComparison.Ordinal);
        Assert.Contains("82,50", payload, StringComparison.Ordinal);
        Assert.Throws<AnalysisException>(() => ResumoValidator.Read("""{"text":"x","highlights":[{"ruleCode":"EFD.APU.006","lineNumbers":[34]}],"limitations":[]}""", ocorrencias));
        Assert.Throws<AnalysisException>(() => ResumoValidator.Read("""{"text":"x","highlights":[],"limitations":[],"executionId":"x"}""", ocorrencias));
        Assert.Single(ResumoValidator.Read("""{"text":"x","highlights":[{"ruleCode":"EFD.APU.006","lineNumbers":[33]}],"limitations":[]}""", ocorrencias).Highlights);
    }

    internal static Task<AnaliseResult> Analisar(byte[] bytes, MemoryAnalysisLedger ledger, FakeGeradorLlm llm, bool resumo = true)
    {
        var medido = new MeasuredLlm(llm, ledger, Options.Create(AnalysisFixtures.Llm));
        var servico = new AnaliseArquivoService(SpedParserTests.Create(records: 1000, fields: 64), new MotorDeRegras(CatalogoRegras.Todas(), Options.Create(new ValidacaoOptions())),
            Options.Create(AnalysisFixtures.Layouts), medido, ledger,
            Options.Create(new AgentDataOptions { TimeoutSeconds = 5 }), Options.Create(new ValidacaoOptions()), new ExplicadorErros(medido, ledger, Options.Create(new ExplicacaoErroOptions())));
        return servico.AnalisarAsync(new MemoryStream(bytes), resumo, AnalysisFixtures.Identity, Token);
    }
}
