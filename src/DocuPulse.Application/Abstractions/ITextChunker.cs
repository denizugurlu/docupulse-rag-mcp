using DocuPulse.Application.Options;
using DocuPulse.Domain.Common;

namespace DocuPulse.Application.Abstractions;

public sealed record TextChunkDraft(
    int ChunkIndex,
    int? PageNumber,
    string? SectionTitle,
    string Content,
    int TokenEstimate);

public interface ITextChunker
{
    Result<IReadOnlyList<TextChunkDraft>> Chunk(
        ParsedDocument document,
        ChunkingOptions? options = null);
}