using Api.RAG.Domain.Knowledge;

namespace Api.RAG.Application.Knowledge.Ports;

internal interface ITextSegmenter
{
    IReadOnlyList<Trecho> Segment(IReadOnlyList<ExtractedPage> pages, ConfiguracaoProcessamento configuration, Guid generationId, DateTimeOffset at);
}
