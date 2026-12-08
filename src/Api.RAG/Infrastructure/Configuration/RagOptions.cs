using Api.RAG.Domain.Knowledge;

namespace Api.RAG.Infrastructure.Configuration;

internal sealed class RagOptions
{
    public string? ConfigurationPurpose { get; set; }
    public ConnectionOptions ConnectionStrings { get; set; } = new();
    public AuthenticationOptions Authentication { get; set; } = new();
    public TransportOptions Transport { get; set; } = new();
    public ProcessingOptions Processing { get; set; } = new();
    public RetrievalOptions Retrieval { get; set; } = new();
    public EmbeddingOptions Embeddings { get; set; } = new();
    public RetentionOptions Retention { get; set; } = new();
    public OpenAiOptions OpenAI { get; set; } = new();

    /// <summary>
    /// A seção OpenAI é a origem preferencial da chave e do modelo de embeddings. Valores explícitos em
    /// Embeddings prevalecem; divergência entre as duas seções é rejeitada pelo validador.
    /// </summary>
    public void ApplyOpenAiSection()
    {
        if (string.IsNullOrWhiteSpace(Embeddings.ApiKey) && !string.IsNullOrWhiteSpace(OpenAI.ApiKey))
        {
            Embeddings.ApiKey = OpenAI.ApiKey;
        }
        if (string.IsNullOrWhiteSpace(Embeddings.Model) && !string.IsNullOrWhiteSpace(OpenAI.EmbeddingModel))
        {
            Embeddings.Model = OpenAI.EmbeddingModel;
        }
    }

    /// <summary>Configuração vigente de extração, segmentação e embedding (Processing + Embeddings).</summary>
    public ConfiguracaoProcessamento ProcessingConfiguration() => new(Processing.ExtractorVersion, Processing.NormalizationVersion,
        Processing.Segmenter, Processing.ChunkTokens, Processing.OverlapTokens, Processing.TokenizerVersion,
        Embeddings.Provider ?? "", Embeddings.Model ?? "", Embeddings.Dimensions ?? 0, "cosine");

    /// <summary>Etapa vetorial: valor explícito ou, se omitido, ativa somente quando há chave do provedor.</summary>
    public bool EmbeddingStageActive => Processing.EmbeddingStageEnabled ??
        (Embeddings.Provider != "OpenAI" || !string.IsNullOrWhiteSpace(Embeddings.ApiKey));
}

internal sealed class OpenAiOptions
{
    public string? ApiKey { get; set; }
    /// <summary>Reservado à futura Api.Agente; a Api.RAG não chama modelos de chat.</summary>
    public string? ChatModel { get; set; }
    public string? EmbeddingModel { get; set; }
    public OpenAiPricingOptions Pricing { get; set; } = new();
}

internal sealed class OpenAiPricingOptions
{
    public string? Currency { get; set; }
    /// <summary>Origem da tabela de preços registrada no consumo.</summary>
    public string? Reference { get; set; }
    /// <summary>Versão da tabela; quando omitida, deriva dos próprios valores configurados.</summary>
    public string? Version { get; set; }
    public ChatPricingOptions Chat { get; set; } = new();
    public EmbeddingPricingOptions Embedding { get; set; } = new();

    public ConsumptionPrice? ToEmbeddingPrice()
    {
        if (Embedding.InputPerMillionTokens is not { } perMillion || string.IsNullOrWhiteSpace(Currency))
        {
            return null;
        }
        var version = string.IsNullOrWhiteSpace(Version)
            ? "cfg-" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(
                string.Join('|', Currency, perMillion.ToString(System.Globalization.CultureInfo.InvariantCulture)))))[..12]
            : Version;
        return new ConsumptionPrice(perMillion, Currency, string.IsNullOrWhiteSpace(Reference) ? "configuration:OpenAI:Pricing" : Reference, version);
    }
}

internal sealed class ChatPricingOptions
{
    public decimal? InputPerMillionTokens { get; set; }
    public decimal? CachedInputPerMillionTokens { get; set; }
    public decimal? OutputPerMillionTokens { get; set; }
}

internal sealed class EmbeddingPricingOptions
{
    public decimal? InputPerMillionTokens { get; set; }
}

internal sealed class ConnectionOptions
{
    public string? Rag { get; set; }
    public string? RagMigration { get; set; }
}

internal sealed class AuthenticationOptions
{
    public bool DisabledForDevelopment { get; set; }
    public string? Authority { get; set; }
    public string? Audience { get; set; }
    public string? Resource { get; set; }
    public bool RequireHttpsMetadata { get; set; } = true;
    public string[] AllowedOrigins { get; set; } = [];
    public string[] AllowedHosts { get; set; } = [];
    public CentralAssignment[] CentralPermissionAssignments { get; set; } = [];
}

/// <summary>Proxies que terminam TLS e encaminham X-Forwarded-Proto/For; vazio = cabeçalhos encaminhados ignorados.</summary>
internal sealed class TransportOptions
{
    public string[] TrustedProxies { get; set; } = [];
    public string[] TrustedNetworks { get; set; } = [];
    public bool TrustsForwardedHeaders => TrustedProxies.Length > 0 || TrustedNetworks.Length > 0;
}

internal sealed class CentralAssignment
{
    public string PrincipalId { get; set; } = "";
    public string[] Permissions { get; set; } = [];
}

internal sealed class ProcessingOptions
{
    public long? MaxFileBytes { get; set; }
    public int? MaxPages { get; set; }
    public int? MaxConcurrentJobs { get; set; }
    public int? TimeoutSeconds { get; set; }
    public int? LeaseSeconds { get; set; }
    public int? MaxPreparationAttempts { get; set; }
    /// <summary>true/false explícito; null ativa a etapa somente quando a chave do provedor está configurada.</summary>
    public bool? EmbeddingStageEnabled { get; set; }
    // Segmentação e normalização da ingestão. Mudar estes valores (ou o modelo/dimensão de Embeddings) exige
    // reingerir os documentos: cada geração guarda a configuração com que foi processada.
    public string Segmenter { get; set; } = "record-sections";
    public string NormalizationVersion { get; set; } = "repeated-lines-v1";
    public int ChunkTokens { get; set; } = 400;
    public int OverlapTokens { get; set; } = 50;
    public string ExtractorVersion { get; set; } = "pdfpig-0.1.16-reading-order-v1";
    public string TokenizerVersion { get; set; } = "whitespace-v1";
}

internal sealed class RetrievalOptions
{
    /// <summary>Quantidade de trechos devolvidos pela busca; padrão 5. Mudar não exige reingestão.</summary>
    public int TopK { get; set; } = 5;
    /// <summary>Similaridade de cosseno mínima por trecho; ausente = sem corte. Mudar não exige reingestão.</summary>
    public double? Threshold { get; set; }
    public int? MaxQueryCharacters { get; set; }
    public int? TimeoutSeconds { get; set; }
    /// <summary>
    /// Relevância mínima da consulta (ADR 0012): se a melhor similaridade de cosseno entre os resultados ficar abaixo,
    /// a busca devolve insufficient_evidence (BELOW_RELEVANCE_THRESHOLD). Mudar não exige reingestão.
    /// Ausente = sem corte. Calibrar por modelo de embedding.
    /// </summary>
    public double? MinTopScore { get; set; }
}

internal sealed class EmbeddingOptions
{
    public string? ApiKey { get; set; }
    public string? Provider { get; set; }
    public string? Model { get; set; }
    public int? Dimensions { get; set; }
    public int? TimeoutSeconds { get; set; }
    public int? MaxAttempts { get; set; }
    public int? RetryDelayMilliseconds { get; set; }
    public bool SdkAutomaticRetriesEnabled { get; set; }
}

internal sealed class RetentionOptions
{
    public string? PolicyVersion { get; set; }
    public string? ApprovalReference { get; set; }
    public int? WithdrawnSourceDays { get; set; }
    public int? SupersededGenerationDays { get; set; }
    public int? OriginalDays { get; set; }
    public int? ReferenceDays { get; set; }
    public int? TombstoneDays { get; set; }
    public int? AuditDays { get; set; }
    public int? QueryDays { get; set; }
    public int? ConsumptionDays { get; set; }
    public bool AutomaticExpurgeEnabled { get; set; }
}
