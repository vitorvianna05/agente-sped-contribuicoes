using Api.RAG.Domain.Knowledge;
using Microsoft.Extensions.Options;

namespace Api.RAG.Infrastructure.Configuration;

internal sealed class RagOptionsValidator(bool allowSynthetic = false, bool allowDevelopment = false) : IValidateOptions<RagOptions>
{
    public ValidateOptionsResult Validate(string? name, RagOptions options)
    {
        var errors = new List<string>();
        (string Key, long? Value)[] requiredLimits =
        [
            ("Processing:MaxFileBytes", options.Processing.MaxFileBytes),
            ("Processing:MaxPages", options.Processing.MaxPages),
            ("Processing:MaxConcurrentJobs", options.Processing.MaxConcurrentJobs),
            ("Processing:TimeoutSeconds", options.Processing.TimeoutSeconds),
            ("Processing:LeaseSeconds", options.Processing.LeaseSeconds),
            ("Processing:MaxPreparationAttempts", options.Processing.MaxPreparationAttempts),
            ("Retrieval:MaxQueryCharacters", options.Retrieval.MaxQueryCharacters),
            ("Retrieval:TimeoutSeconds", options.Retrieval.TimeoutSeconds),
            ("Embeddings:TimeoutSeconds", options.Embeddings.TimeoutSeconds),
            ("Embeddings:MaxAttempts", options.Embeddings.MaxAttempts)
        ];
        var invalidLimits = requiredLimits.Where(limit => limit.Value is not > 0).Select(limit => limit.Key).ToList();
        if (options.Embeddings.RetryDelayMilliseconds is not >= 0)
        {
            invalidLimits.Add("Embeddings:RetryDelayMilliseconds");
        }
        if (invalidLimits.Count > 0)
        {
            errors.Add("Limites, timeout, tentativas e lease devem ser finitos e explícitos. Chaves ausentes ou inválidas: " + string.Join(", ", invalidLimits) + ".");
        }

        if (options.Retrieval.MinTopScore is { } minTopScore && (!double.IsFinite(minTopScore) || minTopScore is < -1 or > 1))
        {
            errors.Add("Retrieval:MinTopScore deve estar entre -1 e 1 (similaridade de cosseno) ou ausente.");
        }

        var localAuthentication = allowDevelopment && options.Authentication.DisabledForDevelopment;
        if (options.Authentication.DisabledForDevelopment && !allowDevelopment)
        {
            errors.Add("Authentication:DisabledForDevelopment exige ambiente Development.");
        }

        if ((!localAuthentication && (!Uri.TryCreate(options.Authentication.Authority, UriKind.Absolute, out var authority) ||
            authority.Scheme != Uri.UriSchemeHttps || string.IsNullOrWhiteSpace(options.Authentication.Audience))) ||
            !Uri.TryCreate(options.Authentication.Resource, UriKind.Absolute, out var resource) ||
            resource.Scheme != Uri.UriSchemeHttps || !options.Authentication.RequireHttpsMetadata ||
            options.Authentication.AllowedHosts.Length == 0 ||
            options.Authentication.AllowedHosts.Any(host => string.IsNullOrWhiteSpace(host) || host.Contains('*', StringComparison.Ordinal)) ||
            options.Authentication.AllowedOrigins.Any(origin => !Uri.TryCreate(origin, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps))
        {
            errors.Add("Identidade, recurso HTTPS e hosts permitidos devem ser explícitos. Verifique Authentication:Authority, Authentication:Audience, Authentication:Resource, Authentication:RequireHttpsMetadata, Authentication:AllowedHosts e Authentication:AllowedOrigins.");
        }

        if ((options.Transport.TrustedProxies ?? []).Any(proxy => !System.Net.IPAddress.TryParse(proxy, out _)) ||
            (options.Transport.TrustedNetworks ?? []).Any(network => !System.Net.IPNetwork.TryParse(network, out var parsed) || parsed.PrefixLength == 0))
        {
            errors.Add("Transport:TrustedProxies exige IPs e Transport:TrustedNetworks exige CIDR específicos (nunca 0.0.0.0/0 ou ::/0).");
        }

        if (options.Embeddings.Dimensions is not > 0 || string.IsNullOrWhiteSpace(options.Embeddings.Provider) ||
            string.IsNullOrWhiteSpace(options.Embeddings.Model) || options.Embeddings.SdkAutomaticRetriesEnabled)
        {
            errors.Add("Embedding requer modelo/dimensão e tentativas controladas sem retries ocultos. Verifique Embeddings:Provider, Embeddings:Model (ou OpenAI:EmbeddingModel), Embeddings:Dimensions e Embeddings:SdkAutomaticRetriesEnabled.");
        }

        if (options.Embeddings.Provider == "Fake" && (!allowSynthetic || options.ConfigurationPurpose != "SyntheticTestsOnly_NotApprovedForProduction"))
        {
            errors.Add("Provider Fake é exclusivo dos testes sintéticos.");
        }
        if (options.Processing.EmbeddingStageEnabled == true && options.Embeddings.Provider == "OpenAI" && string.IsNullOrWhiteSpace(options.Embeddings.ApiKey))
        {
            errors.Add("Etapa OpenAI requer chave externa antes de iniciar o worker. Configure OpenAI:ApiKey (ou Embeddings:ApiKey).");
        }

        var openAi = options.OpenAI;
        if ((!string.IsNullOrWhiteSpace(openAi.EmbeddingModel) && !string.IsNullOrWhiteSpace(options.Embeddings.Model) &&
                openAi.EmbeddingModel != options.Embeddings.Model) ||
            (!string.IsNullOrWhiteSpace(openAi.ApiKey) && !string.IsNullOrWhiteSpace(options.Embeddings.ApiKey) &&
                openAi.ApiKey != options.Embeddings.ApiKey))
        {
            errors.Add("OpenAI:EmbeddingModel/OpenAI:ApiKey divergem de Embeddings:Model/Embeddings:ApiKey; manter uma única origem.");
        }

        var pricing = openAi.Pricing;
        decimal?[] prices = [pricing.Embedding.InputPerMillionTokens, pricing.Chat.InputPerMillionTokens,
            pricing.Chat.CachedInputPerMillionTokens, pricing.Chat.OutputPerMillionTokens];
        if (prices.Any(price => price is < 0) || (prices.Any(price => price.HasValue) && string.IsNullOrWhiteSpace(pricing.Currency)))
        {
            errors.Add("Preços OpenAI devem ser não negativos e acompanhados de OpenAI:Pricing:Currency.");
        }

        try
        {
            options.ProcessingConfiguration().Validate();
        }
        catch (KnowledgeException)
        {
            errors.Add("Configuração de processamento inválida. Verifique Processing:Segmenter (structural, token-window ou record-sections), " +
                "Processing:NormalizationVersion (line-endings-v1 ou repeated-lines-v1), Processing:ChunkTokens > 0, " +
                "0 <= Processing:OverlapTokens < ChunkTokens, Processing:ExtractorVersion, Processing:TokenizerVersion e Embeddings:Provider/Model/Dimensions.");
        }
        if (options.Retrieval.TopK <= 0 || (options.Retrieval.Threshold is { } threshold && (!double.IsFinite(threshold) || threshold is < -1 or > 1)))
        {
            errors.Add("Retrieval:TopK deve ser positivo e Retrieval:Threshold deve estar entre -1 e 1 ou ausente.");
        }
        if (options.Processing.LeaseSeconds <= options.Processing.TimeoutSeconds)
        {
            errors.Add("Lease deve exceder o timeout para permitir finalização protegida.");
        }

        var retention = options.Retention;
        if (new[] { retention.WithdrawnSourceDays, retention.SupersededGenerationDays, retention.OriginalDays,
            retention.ReferenceDays, retention.TombstoneDays, retention.AuditDays, retention.QueryDays, retention.ConsumptionDays }.Any(value => value is <= 0) ||
            retention.AutomaticExpurgeEnabled)
        {
            errors.Add("Retenção ausente permanece pendente; prazo definido deve ser positivo e expurgo manual.");
        }

        if (!string.IsNullOrWhiteSpace(options.ConnectionStrings.Rag))
        {
            try
            {
                var connection = new Npgsql.NpgsqlConnectionStringBuilder(options.ConnectionStrings.Rag);
                if (string.IsNullOrWhiteSpace(connection.Host) || string.IsNullOrWhiteSpace(connection.Database))
                {
                    errors.Add("Conexão da Api.RAG incompleta.");
                }
            }
            catch (ArgumentException)
            {
                errors.Add("Conexão da Api.RAG inválida.");
            }
        }

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }

    public static void RequirePersistence(RagOptions options, bool synthetic)
    {
        if (string.IsNullOrWhiteSpace(options.ConnectionStrings.Rag))
        {
            throw new KnowledgeException("DEPENDENCY_UNAVAILABLE");
        }

        if (string.IsNullOrWhiteSpace(options.Retention.PolicyVersion) ||
            (!synthetic && string.IsNullOrWhiteSpace(options.Retention.ApprovalReference)) ||
            options.Retention.AuditDays is not > 0 || options.Retention.QueryDays is not > 0 ||
            options.Retention.ConsumptionDays is not > 0)
        {
            throw new KnowledgeException("RETENTION_NOT_CONFIGURED");
        }
    }
}
