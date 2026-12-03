using Api.Agente.Analise;
using Api.Agente.Contracts;

namespace Api.Agente.Tests.Unit;

/// <summary>Catálogo determinístico de explicações (ADR 0006): cobre os códigos que a Api.Agente devolve e nunca fica vazio.</summary>
public sealed class CatalogoErrosTests
{
    /// <summary>Todo código de negócio/técnico devolvido ao chamador autenticado tem explicação própria e bem formada.</summary>
    [Theory, Trait("Category", "Unit")]
    [InlineData("STRUCTURAL_FAILURE")]
    [InlineData("LAYOUT_NOT_SUPPORTED")]
    [InlineData("SPED_FILE_EMPTY")]
    [InlineData("SPED_FILE_TOO_LARGE")]
    [InlineData("SPED_LINE_TOO_LONG")]
    [InlineData("SPED_RECORD_LIMIT_EXCEEDED")]
    [InlineData("SPED_FIELD_LIMIT_EXCEEDED")]
    [InlineData("SPED_ISSUE_LIMIT_EXCEEDED")]
    [InlineData("SPED_ENCODING_NOT_SUPPORTED")]
    [InlineData("ENCODING_NOT_SUPPORTED")]
    [InlineData("REQUEST_TOO_LARGE")]
    [InlineData("REQUEST_REJECTED")]
    [InlineData("QUESTION_INVALID")]
    [InlineData("CONTEXT_REQUIRED")]
    [InlineData("NO_EVIDENCE")]
    [InlineData("ANSWER_INVALID")]
    [InlineData("KNOWLEDGE_UNAVAILABLE")]
    [InlineData("KNOWLEDGE_TIMEOUT")]
    [InlineData("KNOWLEDGE_REMOTE_FAILURE")]
    [InlineData("KNOWLEDGE_ACCESS_DENIED")]
    [InlineData("KNOWLEDGE_RESPONSE_INVALID")]
    [InlineData("KNOWLEDGE_REFERENCE_INVALID")]
    [InlineData("KNOWLEDGE_CONTEXT_INVALID")]
    [InlineData("KNOWLEDGE_CONTEXT_REQUIRED")]
    [InlineData("KNOWLEDGE_RESPONSE_TOO_LARGE")]
    [InlineData("KNOWLEDGE_SCHEMA_INCOMPATIBLE")]
    [InlineData("LLM_NOT_CONFIGURED")]
    [InlineData("LLM_UNAVAILABLE")]
    [InlineData("LLM_TIMEOUT")]
    [InlineData("LLM_REFUSED")]
    [InlineData("LLM_INCOMPLETE")]
    [InlineData("LLM_CONTEXT_TOO_LARGE")]
    [InlineData("LLM_OUTPUT_INVALID")]
    [InlineData("AUDIT_NOT_CONFIGURED")]
    [InlineData("AUDIT_UNAVAILABLE")]
    [InlineData("EXECUTION_NOT_FOUND")]
    [InlineData("EXECUTION_NOT_AVAILABLE")]
    [InlineData("OPERATION_TIMEOUT")]
    [InlineData("DEPENDENCY_UNAVAILABLE")]
    [InlineData("PARSER_NOT_CONFIGURED")]
    [InlineData("IDENTITY_REQUIRED")]
    public void CodigoConhecidoTemExplicacao(string codigo)
    {
        Assert.True(CatalogoErros.Conhece(codigo));
        var explicacao = CatalogoErros.Explicar(codigo);
        Assert.Equal((codigo, ErrorExplanation.OrigemSistema), (explicacao.Code, explicacao.Origin));
        Assert.All(new[] { explicacao.Summary, explicacao.ProbableCause, explicacao.Impact }.Concat(explicacao.Steps), texto => Assert.False(string.IsNullOrWhiteSpace(texto)));
        Assert.InRange(explicacao.Steps.Length, 1, 6);
    }

    /// <summary>Código desconhecido recebe a explicação genérica e nunca vai ao modelo; falhas da IA/auditoria e sem evidência também não.</summary>
    [Theory, Trait("Category", "Unit")]
    [InlineData("SOMETHING_NEW", true)]
    [InlineData("LLM_TIMEOUT", true)]
    [InlineData("AUDIT_UNAVAILABLE", true)]
    [InlineData("NO_EVIDENCE", true)]
    [InlineData("ANSWER_INVALID", true)]
    [InlineData("STRUCTURAL_FAILURE", false)]
    [InlineData("KNOWLEDGE_TIMEOUT", false)]
    [InlineData("REQUEST_TOO_LARGE", false)]
    public void SomenteSistemaProtegeOModelo(string codigo, bool somenteSistema)
    {
        Assert.Equal(somenteSistema, CatalogoErros.SomenteSistema(codigo));
        Assert.NotEmpty(CatalogoErros.Explicar(codigo).Steps);
    }

    /// <summary>Validador da explicação do modelo: estrutura estrita, textos não vazios, de 1 a 6 passos.</summary>
    [Fact, Trait("Category", "Unit")]
    public void ValidadorDaExplicacao()
    {
        Assert.Equal(2, ExplicacaoValidator.Read("""{"summary":"s","probableCause":"c","impact":"i","steps":["a","b"]}""").Steps.Length);
        Assert.Throws<AnalysisException>(() => ExplicacaoValidator.Read("""{"summary":"s","probableCause":"c","impact":"i","steps":[]}"""));
        Assert.Throws<AnalysisException>(() => ExplicacaoValidator.Read("""{"summary":" ","probableCause":"c","impact":"i","steps":["a"]}"""));
        Assert.Throws<AnalysisException>(() => ExplicacaoValidator.Read("""{"summary":"s","probableCause":"c","impact":"i","steps":["a"],"origin":"system"}"""));
        Assert.Throws<AnalysisException>(() => ExplicacaoValidator.Read("""{"summary":"s","probableCause":"c","impact":"i","steps":["1","2","3","4","5","6","7"]}"""));
        Assert.Throws<AnalysisException>(() => ExplicacaoValidator.Read("[]"));
    }
}
