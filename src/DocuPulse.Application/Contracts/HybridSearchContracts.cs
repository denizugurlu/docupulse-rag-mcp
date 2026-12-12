namespace DocuPulse.Application.Contracts;

public sealed record HybridSearchRequest(
    string Query,
    int? TopK = null,
    string? DocumentFilter = null,
    string? TagFilter = null);

public sealed record RetrievedChunkDto(
    long ChunkId,
    Guid DocumentId,
    string FileName,
    int ChunkIndex,
    int? PageNumber,
    string? SectionTitle,
    string Content,
    double CosineSimilarity,
    double FtsRankScore,
    double RrfScore);

public sealed record HybridSearchResponse(
    string Query,
    int ReturnedCount,
    string EmbeddingModel,
    IReadOnlyList<RetrievedChunkDto> Results);