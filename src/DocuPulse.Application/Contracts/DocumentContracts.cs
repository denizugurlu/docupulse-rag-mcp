using DocuPulse.Application.Abstractions;
using DocuPulse.Domain.Entities;

namespace DocuPulse.Application.Contracts;

public sealed record IngestDocumentRequest(
    string FileName,
    ReadOnlyMemory<byte> Content,
    IReadOnlyList<string>? Tags = null);

public sealed record IngestDocumentResponse(
    Guid Id,
    string FileName,
    string ContentType,
    long FileSizeBytes,
    int PageCount,
    int ChunkCount,
    IReadOnlyList<string> Tags,
    string EmbeddingModel,
    bool AlreadyExists,
    DateTimeOffset CreatedAt,
    string Status = "Ready");

public sealed record DocumentIngestionJob(
    Guid DocumentId,
    string FileName,
    IReadOnlyList<TextChunkDraft> Drafts);

public sealed record DocumentSummaryDto(
    Guid Id,
    string FileName,
    string ContentType,
    long FileSizeBytes,
    int PageCount,
    int ChunkCount,
    IReadOnlyList<string> Tags,
    string EmbeddingModel,
    string Status,
    DateTimeOffset CreatedAt)
{
    public static DocumentSummaryDto FromDomain(Document doc) => new(
        Id: doc.Id,
        FileName: doc.FileName,
        ContentType: doc.ContentType,
        FileSizeBytes: doc.FileSizeBytes,
        PageCount: doc.PageCount,
        ChunkCount: doc.ChunkCount,
        Tags: doc.Tags.Select(t => t.Value).ToList(),
        EmbeddingModel: doc.EmbeddingModel,
        Status: doc.Status.ToString(),
        CreatedAt: doc.CreatedAt);
}