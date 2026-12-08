using Api.RAG.Domain.Knowledge;
using Api.RAG.Infrastructure.Configuration;

namespace Api.RAG.Tests.Unit;

/// <summary>Invariantes de configuração T007, independentes de serviços externos.</summary>
public sealed class ConfigurationRulesTests
{
    /// <summary>Uma política incompleta nunca autoriza persistência.</summary>
    [Fact]
    [Trait("Category", "Unit")]
    public void MissingRetentionPreventsPersistence()
    {
        var options = new RagOptions();
        options.ConnectionStrings.Rag = "Host=localhost;Database=synthetic;Username=app";
        Assert.Equal("RETENTION_NOT_CONFIGURED", Assert.Throws<KnowledgeException>(() => RagOptionsValidator.RequirePersistence(options, false)).Code);
    }

    /// <summary>
    /// Sem perfis: a configuração de processamento vem de Processing + Embeddings. Valores padrão de segmentação
    /// valem quando omitidos; modelo/dimensão continuam obrigatórios.
    /// </summary>
    [Fact]
    [Trait("Category", "Unit")]
    public void ProcessingConfigurationComesFromCurrentSettings()
    {
        var options = new RagOptions();
        Assert.Throws<KnowledgeException>(() => options.ProcessingConfiguration().Validate());
        options.Embeddings.Provider = "OpenAI";
        options.Embeddings.Model = "text-embedding-3-small";
        options.Embeddings.Dimensions = 1536;
        var configuration = options.ProcessingConfiguration();
        configuration.Validate();
        Assert.Equal(("record-sections", "repeated-lines-v1", 400, 50), (configuration.SegmentationStrategy,
            configuration.NormalizationVersion, configuration.ChunkTokens, configuration.OverlapTokens));
        Assert.Equal(("OpenAI", "text-embedding-3-small", 1536, "cosine"), (configuration.EmbeddingProvider,
            configuration.EmbeddingModel, configuration.EmbeddingDimensions, configuration.EmbeddingMetric));
        Assert.Equal(5, options.Retrieval.TopK);
    }

    /// <summary>Retrieval:MinTopScore é similaridade de cosseno: fora de [-1, 1] ou não finito é recusado.</summary>
    [Theory, Trait("Category", "Unit")]
    [InlineData(1.5)]
    [InlineData(-1.5)]
    [InlineData(double.NaN)]
    public void MinTopScoreForaDoIntervaloFalha(double valor)
    {
        var options = new RagOptions();
        options.Retrieval.MinTopScore = valor;
        var result = new RagOptionsValidator().Validate(null, options);
        Assert.Contains(result.Failures!, failure => failure.Contains("Retrieval:MinTopScore", StringComparison.Ordinal));
        options.Retrieval.MinTopScore = 0.35;
        Assert.DoesNotContain(new RagOptionsValidator().Validate(null, options).Failures ?? [], failure => failure.Contains("Retrieval:MinTopScore", StringComparison.Ordinal));
    }

    /// <summary>Startup não aceita limites ausentes.</summary>
    [Fact]
    [Trait("Category", "Unit")]
    public void MissingLimitsFailValidation()
    {
        Assert.True(new RagOptionsValidator().Validate(null, new RagOptions()).Failed);
    }

    /// <summary>Configuração vazia identifica as chaves necessárias sem incluir valores secretos.</summary>
    [Fact, Trait("Category", "Unit")]
    public void MissingConfigurationNamesRequiredKeys()
    {
        var options = new RagOptions();
        options.Embeddings.ApiKey = "synthetic-secret-must-not-appear";
        var result = new RagOptionsValidator().Validate(null, options);
        var message = string.Join("; ", result.Failures!);
        Assert.Contains("Processing:MaxFileBytes", message, StringComparison.Ordinal);
        Assert.Contains("Processing:MaxPreparationAttempts", message, StringComparison.Ordinal);
        Assert.Contains("Authentication:Authority", message, StringComparison.Ordinal);
        Assert.Contains("Embeddings:Model", message, StringComparison.Ordinal);
        Assert.DoesNotContain(options.Embeddings.ApiKey, message, StringComparison.Ordinal);
    }
}
