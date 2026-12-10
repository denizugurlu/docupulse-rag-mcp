using DocuPulse.Domain.Enums;

namespace DocuPulse.Domain.Entities;

public enum RagQueryStatus
{
    Success = 0,
    CacheHit = 1,
    Refused = 2,
    Failed = 3
}

public sealed record RagQueryLog
{
    public long Id { get; init; }
    public string? TraceId { get; init; }
    public required QueryChannel SourceChannel { get; init; }
    public required string UserQuery { get; init; }
    public Guid? DocumentFilter { get; init; }
    public string? TagFilter { get; init; }
    public bool CacheHit { get; init; }
    public double? CacheSimilarity { get; init; }
    public int RetrievedChunkCount { get; init; }
    public double? TopRrfScore { get; init; }
    public required RagQueryStatus Status { get; init; }
    public required string AiProvider { get; init; }
    public string? ChatModel { get; init; }
    public required string EmbeddingModel { get; init; }
    public int? PromptTokens { get; init; }
    public int? CompletionTokens { get; init; }
    public int LatencyMs { get; init; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
}