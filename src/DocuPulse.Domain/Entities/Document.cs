using DocuPulse.Domain.Common;
using DocuPulse.Domain.Enums;
using DocuPulse.Domain.ValueObjects;

namespace DocuPulse.Domain.Entities;

public sealed class Document
{
    public const long MaxFileSizeBytes = 10 * 1024 * 1024; // 10 MB
    public const int MaxFileNameLength = 255;

    private static readonly HashSet<string> AllowedContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "application/pdf",
        "text/markdown"
    };

    private Document(
        Guid id,
        string fileName,
        string contentType,
        long fileSizeBytes,
        ContentHash contentSha256,
        int pageCount,
        int chunkCount,
        IReadOnlyList<DocumentTag> tags,
        string embeddingModel,
        DocumentStatus status,
        DateTimeOffset createdAt)
    {
        Id = id;
        FileName = fileName;
        ContentType = contentType;
        FileSizeBytes = fileSizeBytes;
        ContentSha256 = contentSha256;
        PageCount = pageCount;
        ChunkCount = chunkCount;
        Tags = tags;
        EmbeddingModel = embeddingModel;
        Status = status;
        CreatedAt = createdAt;
    }

    public Guid Id { get; }
    public string FileName { get; }
    public string ContentType { get; }
    public long FileSizeBytes { get; }
    public ContentHash ContentSha256 { get; }
    public int PageCount { get; }
    public int ChunkCount { get; private set; }
    public IReadOnlyList<DocumentTag> Tags { get; }
    public string EmbeddingModel { get; }
    public DocumentStatus Status { get; private set; }
    public DateTimeOffset CreatedAt { get; }

    public static Result<Document> Create(
        string fileName,
        string contentType,
        long fileSizeBytes,
        ContentHash contentSha256,
        int pageCount,
        string embeddingModel,
        IEnumerable<DocumentTag>? tags = null,
        Guid? id = null,
        DateTimeOffset? createdAt = null)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return Error.Validation("Document.FileNameEmpty", "Dosya adı boş olamaz.");
        }

        string cleanFileName = Path.GetFileName(fileName.Trim());
        if (string.IsNullOrWhiteSpace(cleanFileName) || cleanFileName.Length > MaxFileNameLength)
        {
            return Error.Validation(
                "Document.FileNameInvalid",
                $"Dosya adı geçerli olmalı ve en fazla {MaxFileNameLength} karakter içermelidir.");
        }

        if (string.IsNullOrWhiteSpace(contentType) || !AllowedContentTypes.Contains(contentType.Trim()))
        {
            return Error.Validation(
                "Document.UnsupportedContentType",
                "Yalnızca PDF (application/pdf) ve Markdown (text/markdown) dosyaları desteklenir.");
        }

        if (fileSizeBytes <= 0)
        {
            return Error.Validation("Document.EmptyFile", "Dosya içeriği boş olamaz.");
        }

        if (fileSizeBytes > MaxFileSizeBytes)
        {
            return Error.PayloadTooLarge(
                "Document.FileTooLarge",
                $"Dosya boyutu en fazla {MaxFileSizeBytes / (1024 * 1024)} MB olabilir.");
        }

        if (pageCount < 1)
        {
            return Error.Validation("Document.InvalidPageCount", "Sayfa sayısı en az 1 olmalıdır.");
        }

        if (string.IsNullOrWhiteSpace(embeddingModel))
        {
            return Error.Validation("Document.EmbeddingModelEmpty", "Embedding model adı boş olamaz.");
        }

        List<DocumentTag> distinctTags = tags is null
            ? []
            : tags.Distinct().ToList();

        return new Document(
            id: id ?? Guid.NewGuid(),
            fileName: cleanFileName,
            contentType: contentType.Trim().ToLowerInvariant(),
            fileSizeBytes: fileSizeBytes,
            contentSha256: contentSha256,
            pageCount: pageCount,
            chunkCount: 0,
            tags: distinctTags,
            embeddingModel: embeddingModel.Trim(),
            status: DocumentStatus.Processing,
            createdAt: createdAt ?? DateTimeOffset.UtcNow);
    }

    public static Document Rehydrate(
        Guid id,
        string fileName,
        string contentType,
        long fileSizeBytes,
        ContentHash contentSha256,
        int pageCount,
        int chunkCount,
        IReadOnlyList<DocumentTag> tags,
        string embeddingModel,
        DocumentStatus status,
        DateTimeOffset createdAt)
    {
        return new Document(
            id,
            fileName,
            contentType,
            fileSizeBytes,
            contentSha256,
            pageCount,
            chunkCount,
            tags,
            embeddingModel,
            status,
            createdAt);
    }

    public Result MarkReady(int chunkCount)
    {
        if (chunkCount <= 0)
        {
            return Result.Failure(
                Error.Validation("Document.InvalidChunkCount", "Hazır durumdaki dokümanın en az 1 parçası olmalıdır."));
        }

        ChunkCount = chunkCount;
        Status = DocumentStatus.Ready;
        return Result.Success();
    }

    public void MarkFailed()
    {
        Status = DocumentStatus.Failed;
    }
}