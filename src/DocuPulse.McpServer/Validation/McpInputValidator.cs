using DocuPulse.Domain.Common;

namespace DocuPulse.McpServer.Validation;

public sealed record ValidatedSearchArgs(
    string Query,
    int TopK,
    string? DocumentFilter);

public sealed record ValidatedChunkArgs(
    Guid DocumentId,
    int ChunkIndex);

public static class McpInputValidator
{
    public const int MinQueryLength = 2;
    public const int MaxQueryLength = 500;
    public const int MinTopK = 1;
    public const int MaxTopK = 15;
    public const int MaxDocumentFilterLength = 255;
    public const int MaxChunkIndex = 2000;

    public static Result<ValidatedSearchArgs> ValidateSearch(
        string? query,
        int topK,
        string? documentFilter)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return Error.Validation("Mcp.QueryEmpty", "Arama sorgusu (query) boş olamaz.");
        }

        string normalizedQuery = query.Trim();
        if (normalizedQuery.Length < MinQueryLength || normalizedQuery.Length > MaxQueryLength)
        {
            return Error.Validation(
                "Mcp.QueryLengthInvalid",
                $"Arama sorgusu {MinQueryLength} ile {MaxQueryLength} karakter arasında olmalıdır.");
        }

        if (topK < MinTopK || topK > MaxTopK)
        {
            return Error.Validation(
                "Mcp.TopKOutOfRange",
                $"topK değeri {MinTopK} ile {MaxTopK} arasında olmalıdır (gelen: {topK}).");
        }

        string? normalizedFilter = string.IsNullOrWhiteSpace(documentFilter)
            ? null
            : documentFilter.Trim();

        if (normalizedFilter is not null && normalizedFilter.Length > MaxDocumentFilterLength)
        {
            return Error.Validation(
                "Mcp.DocumentFilterTooLong",
                $"documentFilter en fazla {MaxDocumentFilterLength} karakter olabilir.");
        }

        return new ValidatedSearchArgs(normalizedQuery, topK, normalizedFilter);
    }

    public static Result<ValidatedChunkArgs> ValidateGetChunk(string? documentId, int chunkIndex)
    {
        Result<Guid> idResult = ValidateDocumentId(documentId);
        if (idResult.IsFailure)
        {
            return idResult.Error;
        }

        if (chunkIndex < 0 || chunkIndex > MaxChunkIndex)
        {
            return Error.Validation(
                "Mcp.ChunkIndexOutOfRange",
                $"chunkIndex 0 ile {MaxChunkIndex} arasında olmalıdır (gelen: {chunkIndex}).");
        }

        return new ValidatedChunkArgs(idResult.Value, chunkIndex);
    }

    public static Result<Guid> ValidateDocumentId(string? rawDocumentId)
    {
        if (string.IsNullOrWhiteSpace(rawDocumentId) ||
            !Guid.TryParse(rawDocumentId.Trim(), out Guid parsed) ||
            parsed == Guid.Empty)
        {
            return Error.Validation(
                "Mcp.InvalidDocumentId",
                "documentId geçerli ve boş olmayan bir UUID formatında olmalıdır.");
        }

        return parsed;
    }
}