using DocuPulse.Application.Contracts;

namespace DocuPulse.Application.Abstractions;

public sealed record SemanticCacheScope(
    string EmbeddingModel,
    string ChatModel,
    int TopK,
    string? DocumentFilter,
    string? TagFilter);

public sealed record SemanticCacheHit(
    string Answer,
    IReadOnlyList<CitationDto> Citations,
    double Similarity);

public interface ISemanticCacheService
{
    Task<SemanticCacheHit?> TryGetAsync(
        ReadOnlyMemory<float> queryEmbedding,
        SemanticCacheScope scope,
        CancellationToken cancellationToken = default);

    Task SetAsync(
        ReadOnlyMemory<float> queryEmbedding,
        SemanticCacheScope scope,
        string answer,
        IReadOnlyList<CitationDto> citations,
        CancellationToken cancellationToken = default);

    Task InvalidateAsync(CancellationToken cancellationToken = default);
}