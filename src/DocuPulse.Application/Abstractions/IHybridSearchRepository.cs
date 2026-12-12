using DocuPulse.Application.Contracts;

namespace DocuPulse.Application.Abstractions;

public sealed record HybridSearchQuery(
    string QueryText,
    ReadOnlyMemory<float> QueryEmbedding,
    string EmbeddingModel,
    int CandidateLimit,
    int RrfK,
    int TopK,
    double MinCosineSimilarity,
    double MinRrfScore,
    Guid? DocumentId = null,
    string? FileNamePattern = null,
    string? Tag = null);

public interface IHybridSearchRepository
{
    Task<IReadOnlyList<RetrievedChunkDto>> SearchAsync(
        HybridSearchQuery query,
        CancellationToken cancellationToken = default);
}