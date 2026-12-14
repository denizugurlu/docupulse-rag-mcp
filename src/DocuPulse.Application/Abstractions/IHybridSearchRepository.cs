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

public sealed record ChunkWindowKey(Guid DocumentId, int ChunkIndex);

public interface IHybridSearchRepository
{
    Task<IReadOnlyList<RetrievedChunkDto>> SearchAsync(
        HybridSearchQuery query,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Small-to-Big bağlam genişletmesi için istenen (document_id, chunk_index) komşu parçalarını
    /// N+1 sorgu oluşturmadan tek bir PostgreSQL batch sorgusuyla getirir.
    /// </summary>
    Task<IReadOnlyList<RetrievedChunkDto>> GetNeighborChunksAsync(
        IReadOnlyList<ChunkWindowKey> keys,
        CancellationToken cancellationToken = default);
}