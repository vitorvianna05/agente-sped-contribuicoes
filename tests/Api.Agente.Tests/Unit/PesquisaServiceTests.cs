using Api.Agente.Analise;
using Api.Agente.Contracts;
using Api.Agente.Infrastructure.Consumption;
using Api.Agente.Infrastructure.Persistence;
using Api.Agente.Llm;
using Api.Agente.Pesquisa;
using Api.Agente.Tests.Fixtures;
using Microsoft.Extensions.Options;

namespace Api.Agente.Tests.Unit;

/// <summary>AG022: pesquisa com MCP sintético e gerador falso; sem evidência não chama o LLM e citações são resolvidas.</summary>
public sealed class PesquisaServiceTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private static readonly PesquisaRequest Pergunta = new("Como informar DT_INI no registro 0000?", "synthetic-type", "synthetic-layout");

    /// <summary>Resposta validada cita a referência resolvida; citação enriquecida pelo sistema.</summary>
    [Fact, Trait("Category", "Unit")]
    public async Task RespostaCitaReferenciaResolvida()
    {
        var (ledger, llm, knowledge) = (new MemoryAnalysisLedger(), new FakeGeradorLlm(), new FakeKnowledge());
        var resultado = await Pesquisar(Pergunta, ledger, llm, knowledge);
        Assert.Equal("answered", resultado.Status);
        var citacao = Assert.Single(resultado.Citations);
        Assert.Equal((AnalysisFixtures.Evidence.ReferenceId, AnalysisFixtures.Evidence.Text), (citacao.ReferenceId, citacao.Text));
        Assert.Equal(["BuscarConhecimento", "ResolverReferencia"], resultado.KnowledgeCalls.Select(item => item.Operation));
        Assert.Equal(Pergunta.Pergunta, Assert.Single(knowledge.Queries));
        Assert.Equal((OperationTypes.Pesquisa, "answered"), (ledger.Executions.Values.Single().OperationType, ledger.Executions.Values.Single().State));
        Assert.Equal(LlmPrompts.RespostaVersion, Assert.Single(ledger.Attempts.Values).PromptVersion);
    }

    /// <summary>Sem evidência: no_evidence sem chamar o LLM; modelo que declara insuficiência devolve os trechos.</summary>
    [Fact, Trait("Category", "Unit")]
    public async Task SemEvidenciaNaoChamaLlm()
    {
        var llm = new FakeGeradorLlm();
        var vazio = await Pesquisar(Pergunta, new MemoryAnalysisLedger(), llm, new FakeKnowledge("empty"));
        Assert.Equal(("no_evidence", 0), (vazio.Status, llm.Calls));
        Assert.Null(vazio.Answer);
        var insuficiente = await Pesquisar(Pergunta, new MemoryAnalysisLedger(), new FakeGeradorLlm("insufficient"), new FakeKnowledge());
        Assert.Equal("no_evidence", insuficiente.Status);
        Assert.Single(insuficiente.Citations);
    }

    /// <summary>Pergunta vazia, longa ou contexto parcial → invalid_context sem MCP.</summary>
    [Theory, Trait("Category", "Unit")]
    [InlineData("", "synthetic-type", "synthetic-layout", "QUESTION_INVALID")]
    [InlineData("pergunta", "synthetic-type", null, "CONTEXT_REQUIRED")]
    [InlineData("pergunta", null, null, "CONTEXT_REQUIRED")]
    [InlineData("long", "synthetic-type", "synthetic-layout", "QUESTION_INVALID")]
    public async Task ContextoInvalidoNaoConsultaRag(string pergunta, string? tipo, string? versao, string codigo)
    {
        var knowledge = new FakeKnowledge();
        var resultado = await Pesquisar(new(pergunta == "long" ? new string('x', 1001) : pergunta, tipo, versao), new MemoryAnalysisLedger(), new FakeGeradorLlm(), knowledge);
        Assert.Equal(("invalid_context", codigo), (resultado.Status, resultado.ErrorCode));
        Assert.Equal(0, knowledge.Calls);
    }

    /// <summary>Contexto ausente usa o padrão configurado.</summary>
    [Fact, Trait("Category", "Unit")]
    public async Task ContextoPadraoConfigurado()
    {
        var resultado = await Pesquisar(new("pergunta"), new MemoryAnalysisLedger(), new FakeGeradorLlm(), new FakeKnowledge(),
            new PesquisaOptions { TipoDocumentoPadrao = "synthetic-type", VersaoLayoutPadrao = "synthetic-layout" });
        Assert.Equal(("answered", "synthetic-layout"), (resultado.Status, resultado.Context!.VersaoLayout));
    }

    /// <summary>
    /// Falhas de MCP, referência, gerador e citação inventada → failed sem resposta nem citações, sempre com explicação estruturada.
    /// Falhas do conhecimento são explicadas pelo LLM (1 chamada erro-v1); falhas do próprio gerador só pelo catálogo.
    /// </summary>
    [Theory, Trait("Category", "Unit")]
    [InlineData("failure", "valid", "KNOWLEDGE_UNAVAILABLE", 1, "llm")]
    [InlineData("remote_failure", "valid", "KNOWLEDGE_REMOTE_FAILURE", 1, "llm")]
    [InlineData("invalid-reference", "valid", "KNOWLEDGE_REFERENCE_INVALID", 1, "llm")]
    [InlineData("withdrawn", "valid", "KNOWLEDGE_REFERENCE_INVALID", 1, "llm")]
    [InlineData("valid", "invented", "ANSWER_INVALID", 2, "system")]
    [InlineData("valid", "refusal", "LLM_REFUSED", 1, "system")]
    public async Task FalhasNuncaProduzemResposta(string conhecimento, string gerador, string codigo, int chamadas, string origem)
    {
        var llm = new FakeGeradorLlm(gerador);
        var resultado = await Pesquisar(Pergunta, new MemoryAnalysisLedger(), llm, new FakeKnowledge(conhecimento));
        Assert.Equal(("failed", codigo), (resultado.Status, resultado.ErrorCode));
        Assert.Null(resultado.Answer);
        Assert.Empty(resultado.Citations);
        Assert.Equal(chamadas, llm.Calls);
        Assert.Equal((codigo, origem), (resultado.ErrorExplanation!.Code, resultado.ErrorExplanation.Origin));
    }

    /// <summary>Sem evidência não chama o LLM nem para explicar (NO_EVIDENCE do catálogo); contexto inválido é explicado pela IA.</summary>
    [Fact, Trait("Category", "Unit")]
    public async Task SemEvidenciaExplicadaPeloCatalogo()
    {
        var llm = new FakeGeradorLlm();
        var vazio = await Pesquisar(Pergunta, new MemoryAnalysisLedger(), llm, new FakeKnowledge("empty"));
        Assert.Equal(("no_evidence", PesquisaResult.SemEvidencia, ErrorExplanation.OrigemSistema),
            (vazio.Status, vazio.ErrorExplanation!.Code, vazio.ErrorExplanation.Origin));
        Assert.Equal(0, llm.Calls);

        var invalida = await Pesquisar(Pergunta with { Pergunta = " " }, new MemoryAnalysisLedger(), llm, new FakeKnowledge());
        Assert.Equal(("invalid_context", "QUESTION_INVALID", ErrorExplanation.OrigemLlm),
            (invalida.Status, invalida.ErrorExplanation!.Code, invalida.ErrorExplanation.Origin));
        Assert.Equal(LlmPrompts.ErroVersion, Assert.Single(llm.Prompts).Version);
    }

    /// <summary>Resposta com evidência não traz explicação de erro.</summary>
    [Fact, Trait("Category", "Unit")]
    public async Task RespostaNaoTemExplicacao() =>
        Assert.Null((await Pesquisar(Pergunta, new MemoryAnalysisLedger(), new FakeGeradorLlm(), new FakeKnowledge())).ErrorExplanation);

    /// <summary>Validador da resposta: citação inexistente, duplicada ou ausente com evidência suficiente é rejeitada.</summary>
    [Fact, Trait("Category", "Unit")]
    public void ValidadorDaResposta()
    {
        var evidencias = new[] { AnalysisFixtures.Evidence };
        var id = AnalysisFixtures.Evidence.ReferenceId;
        Assert.Single(RespostaValidator.Read($$"""{"resposta":"r","citacoes":["{{id}}"],"evidenciaInsuficiente":false,"limitacoes":[]}""", evidencias).Citacoes);
        Assert.Throws<AnalysisException>(() => RespostaValidator.Read($$"""{"resposta":"r","citacoes":["{{Guid.NewGuid()}}"],"evidenciaInsuficiente":false,"limitacoes":[]}""", evidencias));
        Assert.Throws<AnalysisException>(() => RespostaValidator.Read($$"""{"resposta":"r","citacoes":["{{id}}","{{id}}"],"evidenciaInsuficiente":false,"limitacoes":[]}""", evidencias));
        Assert.Throws<AnalysisException>(() => RespostaValidator.Read("""{"resposta":"r","citacoes":[],"evidenciaInsuficiente":false,"limitacoes":[]}""", evidencias));
        Assert.Empty(RespostaValidator.Read("""{"resposta":"r","citacoes":[],"evidenciaInsuficiente":true,"limitacoes":[]}""", evidencias).Citacoes);
    }

    private static Task<PesquisaResult> Pesquisar(PesquisaRequest pedido, MemoryAnalysisLedger ledger, FakeGeradorLlm llm, FakeKnowledge knowledge, PesquisaOptions? opcoes = null)
    {
        var medido = new MeasuredLlm(llm, ledger, Options.Create(AnalysisFixtures.Llm));
        return new PesquisaService(knowledge, medido, ledger, Options.Create(opcoes ?? new PesquisaOptions()),
            Options.Create(new AgentDataOptions { TimeoutSeconds = 5 }), new ExplicadorErros(medido, ledger, Options.Create(new ExplicacaoErroOptions())))
            .PesquisarAsync(pedido, AnalysisFixtures.Identity, Token);
    }
}
