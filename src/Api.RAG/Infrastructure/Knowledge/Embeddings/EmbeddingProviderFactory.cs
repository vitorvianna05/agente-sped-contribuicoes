using Api.RAG.Application.Knowledge.Ports;
using Api.RAG.Domain.Knowledge;
using Api.RAG.Infrastructure.Configuration;
using Api.RAG.Infrastructure.Knowledge.Persistence;
using Microsoft.Extensions.Options;

namespace Api.RAG.Infrastructure.Knowledge.Embeddings;

internal sealed class EmbeddingProviderFactory(IEmbeddingProvider provider, ConsumptionRepository consumption,
    TimeProvider clock, IOptions<RagOptions> configured) : IEmbeddingProviderFactory
{
    public IEmbeddingProvider Create(ConfiguracaoProcessamento configuration)
    {
        configuration.Validate();
        var options = configured.Value.Embeddings;
        return new MeasuredEmbeddingProvider(provider, consumption, clock, new EmbeddingOptions
        {
            Provider = configuration.EmbeddingProvider,
            Model = configuration.EmbeddingModel,
            Dimensions = configuration.EmbeddingDimensions,
            TimeoutSeconds = options.TimeoutSeconds,
            MaxAttempts = options.MaxAttempts,
            RetryDelayMilliseconds = options.RetryDelayMilliseconds,
            SdkAutomaticRetriesEnabled = false
        }, configuration.EmbeddingProvider == "OpenAI" ? configured.Value.OpenAI.Pricing.ToEmbeddingPrice() : null);
    }
}
