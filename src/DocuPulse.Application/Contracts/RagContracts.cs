namespace DocuPulse.Application.Contracts;

public sealed record ChatTurnDto(
    string Role,
    string Content);

public sealed record RagChatRequest(
    string Question,
    int? TopK = null,
    string? DocumentFilter = null,
    string? TagFilter = null,
    IReadOnlyList<ChatTurnDto>? History = null);

public sealed record CitationDto(
    Guid DocumentId,
    string FileName,
    int? PageNumber,
    string? SectionTitle,
    int ChunkIndex,
    double RrfScore)
{
    public string FormatLabel()
    {
        if (PageNumber.HasValue)
        {
            return $"[{FileName}, s. {PageNumber.Value}]";
        }

        if (!string.IsNullOrWhiteSpace(SectionTitle))
        {
            return $"[{FileName}, #{SectionTitle}]";
        }

        return $"[{FileName}, parça #{ChunkIndex}]";
    }

    public static CitationDto FromRetrievedChunk(RetrievedChunkDto chunk) => new(
        DocumentId: chunk.DocumentId,
        FileName: chunk.FileName,
        PageNumber: chunk.PageNumber,
        SectionTitle: chunk.SectionTitle,
        ChunkIndex: chunk.ChunkIndex,
        RrfScore: chunk.RrfScore);
}

public sealed record RagDoneMetadata(
    bool CacheHit,
    bool Refused,
    int LatencyMs,
    string? TraceId,
    string Model,
    int? PromptTokens,
    int? CompletionTokens,
    string? RewrittenQuery = null);

public enum RagStreamEventType
{
    Token,
    Citations,
    Done,
    Error
}

public sealed record RagStreamEvent(
    RagStreamEventType EventType,
    string? Text = null,
    IReadOnlyList<CitationDto>? Citations = null,
    RagDoneMetadata? Done = null,
    string? ErrorCode = null,
    string? ErrorMessage = null)
{
    public static RagStreamEvent FromToken(string text) =>
        new(RagStreamEventType.Token, Text: text);

    public static RagStreamEvent FromCitations(IReadOnlyList<CitationDto> citations) =>
        new(RagStreamEventType.Citations, Citations: citations);

    public static RagStreamEvent FromDone(RagDoneMetadata metadata) =>
        new(RagStreamEventType.Done, Done: metadata);

    public static RagStreamEvent FromError(string code, string message) =>
        new(RagStreamEventType.Error, ErrorCode: code, ErrorMessage: message);
}