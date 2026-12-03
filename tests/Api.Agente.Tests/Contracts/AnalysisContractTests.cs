using System.Text.Json;
using Api.Agente.Analise;
using Api.Agente.Contracts;
using Api.Agente.Domain.Validacao;

namespace Api.Agente.Tests.Contracts;

/// <summary>Envelopes 2.1 (análise) e 1.1 (pesquisa) separados do JSON do LLM; nenhum estado significa conformidade.</summary>
public sealed class AnalysisContractTests
{
    private static readonly RegrasExecutadas Regras = new("efd-006-v1", ["EFD.ARQ.001"], []);

    /// <summary>Estados técnicos explícitos; completed não admite regra não realizada nem resumo em failed/unsupported.</summary>
    [Theory, Trait("Category", "Contract")]
    [InlineData("completed")]
    [InlineData("partial")]
    [InlineData("failed")]
    [InlineData("unsupported")]
    public void AnaliseTemEstadosTecnicosExplicitos(string status)
    {
        var falha = status is "failed" or "unsupported";
        var codigo = falha ? "STRUCTURAL_FAILURE" : null;
        var resultado = new AnaliseResult(AnaliseResult.Versao, Guid.NewGuid(), "system-correlation", status, codigo, null, Regras, [],
            new(0, 0, 0), false, null, ["FISCAL_SUFFICIENCY_NOT_ASSESSED"], true, falha ? CatalogoErros.Explicar("STRUCTURAL_FAILURE") : null);
        resultado.Validate();
        // Falha exige explicação estruturada com o mesmo código; sucesso não traz explicação.
        Assert.Throws<JsonException>(() => (resultado with { ErrorExplanation = falha ? null : CatalogoErros.Explicar("STRUCTURAL_FAILURE") }).Validate());
        if (falha) { Assert.Throws<JsonException>(() => (resultado with { ErrorExplanation = CatalogoErros.Explicar("LAYOUT_NOT_SUPPORTED") }).Validate()); }
        Assert.Throws<JsonException>(() => (resultado with { Status = "compliant" }).Validate());
        Assert.Throws<JsonException>(() => (resultado with { HumanReviewRequired = false }).Validate());
        Assert.Throws<JsonException>(() => (resultado with { Status = "completed", Rules = Regras with { NotPerformed = [new("EFD.CMP.001", MotivoNaoRealizada.DependenciaFalhou, [])] } }).Validate());
        Assert.Throws<JsonException>(() => (resultado with { Status = "failed", Summary = new("x", [], []) }).Validate());
        Assert.Throws<JsonException>(() => (resultado with { FindingCounts = new(1, 0, 0) }).Validate());
    }

    /// <summary>Pesquisa: answered exige resposta e citação; falha não traz citações.</summary>
    [Fact, Trait("Category", "Contract")]
    public void PesquisaExigeCitacaoQuandoResponde()
    {
        var resultado = new PesquisaResult(PesquisaResult.Versao, Guid.NewGuid(), "c", "no_evidence", null, null, null, [], ["FISCAL_SUFFICIENCY_NOT_ASSESSED"], [],
            CatalogoErros.Explicar(PesquisaResult.SemEvidencia));
        resultado.Validate();
        Assert.Throws<JsonException>(() => (resultado with { ErrorExplanation = null }).Validate());
        Assert.Throws<JsonException>(() => (resultado with { ErrorExplanation = CatalogoErros.Explicar("QUESTION_INVALID") }).Validate());
        Assert.Throws<JsonException>(() => (resultado with { Status = "answered", Answer = "x" }).Validate());
        (resultado with { Status = "answered", Answer = "x", Citations = [Citacao.De(Fixtures.AnalysisFixtures.Evidence)], ErrorExplanation = null }).Validate();
        Assert.Throws<JsonException>(() => (resultado with { Status = "answered" }).Validate());
        Assert.Throws<JsonException>(() => (resultado with { Limitations = [] }).Validate());
    }

    /// <summary>JSON do modelo não atribui metadados de execução do sistema (campos extras são rejeitados).</summary>
    [Fact, Trait("Category", "Contract")]
    public void JsonDoModeloSeparadoDoEnvelope()
    {
        var resumo = JsonSerializer.Serialize(new ResumoDraft("Resumo", [], []), AnalysisJson.Options);
        var resposta = JsonSerializer.Serialize(new RespostaDraft("Resposta", [], true, []), AnalysisJson.Options);
        Assert.DoesNotContain("executionId", resumo + resposta, StringComparison.Ordinal);
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<ResumoDraft>(resumo.TrimEnd('}') + ",\"executionId\":\"invented\"}", AnalysisJson.Options));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<RespostaDraft>(resposta.TrimEnd('}') + ",\"status\":\"completed\"}", AnalysisJson.Options));
    }
}
