namespace Api.RAG.Domain.Knowledge;

/// <summary>
/// Configuração de extração, segmentação e embedding vigente (Processing + Embeddings). Não há perfis nem
/// identificadores: a ingestão usa a configuração atual e grava uma cópia dela em cada geração. Trocar modelo,
/// dimensão ou segmentação exige reingerir os documentos; a busca só considera gerações do modelo/dimensão atuais.
/// </summary>
internal sealed record ConfiguracaoProcessamento(string ExtractorVersion, string NormalizationVersion,
    string SegmentationStrategy, int ChunkTokens, int OverlapTokens, string TokenizerVersion,
    string EmbeddingProvider, string EmbeddingModel, int EmbeddingDimensions, string EmbeddingMetric)
{
    public void Validate()
    {
        if (ExtractorVersion != "pdfpig-0.1.16-reading-order-v1" ||
            NormalizationVersion is not ("line-endings-v1" or "repeated-lines-v1") ||
            TokenizerVersion != "whitespace-v1" || SegmentationStrategy is not ("structural" or "token-window" or "record-sections") ||
            ChunkTokens <= 0 || OverlapTokens < 0 || OverlapTokens >= ChunkTokens ||
            EmbeddingDimensions <= 0 || EmbeddingMetric != "cosine" ||
            string.IsNullOrWhiteSpace(EmbeddingProvider) || string.IsNullOrWhiteSpace(EmbeddingModel))
        {
            throw new KnowledgeException("PROCESSING_CONFIGURATION_INVALID");
        }
    }
}
