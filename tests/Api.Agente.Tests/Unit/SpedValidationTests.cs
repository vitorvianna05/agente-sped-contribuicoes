using Api.Agente.Infrastructure;
using Api.Agente.Pesquisa;
using Api.Agente.Tests.Fixtures;
using Api.Agente.Validacao;

namespace Api.Agente.Tests.Unit;

/// <summary>Configuração do leiaute, das regras e da pesquisa é validada no startup.</summary>
public sealed class SpedValidationTests
{
    /// <summary>Perfis sem fonte/aprovação ou com períodos sobrepostos são rejeitados.</summary>
    [Fact, Trait("Category", "Unit")]
    public void UnapprovedAndAmbiguousMappingsCannotStart()
    {
        var options = AnalysisFixtures.Layouts;
        var validator = new AnalysisOptionsValidator();
        Assert.True(validator.Validate(null, options).Succeeded);
        options.Profiles[0].ApprovalReference = "";
        Assert.True(validator.Validate(null, options).Failed);
        options = AnalysisFixtures.Layouts;
        options.Profiles = [options.Profiles[0], options.Profiles[0]];
        Assert.True(validator.Validate(null, options).Failed);
        options = AnalysisFixtures.Layouts;
        options.Profiles = [options.Profiles[0], AnalysisFixtures.Layouts.Profiles[0]];
        Assert.True(validator.Validate(null, options).Failed);
    }

    /// <summary>Limites de ocorrências positivos, regras com código EFD.*, contexto padrão completo ou ausente.</summary>
    [Fact, Trait("Category", "Unit")]
    public void ValidacaoEPesquisaExigemConfiguracaoCoerente()
    {
        var validator = new AnalysisOptionsValidator();
        Assert.True(validator.Validate(null, new ValidacaoOptions()).Succeeded);
        Assert.True(validator.Validate(null, new ValidacaoOptions { MaxOcorrencias = 0 }).Failed);
        Assert.True(validator.Validate(null, new ValidacaoOptions { Regras = { ["X.1"] = new() } }).Failed);
        Assert.True(validator.Validate(null, new PesquisaOptions()).Succeeded);
        Assert.True(validator.Validate(null, new PesquisaOptions { TipoDocumentoPadrao = "EFD-Contribuicoes" }).Failed);
        Assert.True(validator.Validate(null, new PesquisaOptions { MaxPerguntaCaracteres = 0 }).Failed);
    }
}
