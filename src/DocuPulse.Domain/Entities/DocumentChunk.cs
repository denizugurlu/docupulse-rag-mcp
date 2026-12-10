using DocuPulse.Domain.Common;

namespace DocuPulse.Domain.Entities;

public sealed class DocumentChunk
{
    public const int ExpectedVectorDimensions = 768;
    public const int MaxSectionTitleLength = 255;

    private DocumentChunk(
        long id,
        Guid documentId,
        int chunkIndex,
        int? pageNumber,
        string? sectionTitle,
        string content,
        int tokenEstimate,
        string embeddingModel,
        ReadOnlyMemory<float> embedding,
        DateTimeOffset createdAt)
    {
        Id = id;
        DocumentId = documentId;
        ChunkIndex = chunkIndex;
        PageNumber = pageNumber;
        SectionTitle = sectionTitle;
        Content = content;
        TokenEstimate = tokenEstimate;
        EmbeddingModel = embeddingModel;
        Embedding = embedding;
        CreatedAt = createdAt;
    }

    public long Id { get; }
    public Guid DocumentId { get; }
    public int ChunkIndex { get; }
    public int? PageNumber { get; }
    public string? SectionTitle { get; }
    public string Content { get; }
    public int TokenEstimate { get; }
    public string EmbeddingModel { get; }
    public ReadOnlyMemory<float> Embedding { get; }
    public DateTimeOffset CreatedAt { get; }

    public static Result<DocumentChunk> Create(
        Guid documentId,
        int chunkIndex,
        string content,
        int tokenEstimate,
        string embeddingModel,
        ReadOnlyMemory<float> embedding,
        int? pageNumber = null,
        string? sectionTitle = null,
        long id = 0,
        DateTimeOffset? createdAt = null)
    {
        if (documentId == Guid.Empty)
        {
            return Error.Validation("DocumentChunk.DocumentIdEmpty", "Parça geçerli bir dokümana bağlı olmalıdır.");
        }

        if (chunkIndex < 0)
        {
            return Error.Validation("DocumentChunk.InvalidIndex", "Parça indeksi negatif olamaz.");
        }

        if (pageNumber is < 1)
        {
            return Error.Validation("DocumentChunk.InvalidPageNumber", "Sayfa numarası en az 1 olmalıdır.");
        }

        if (string.IsNullOrWhiteSpace(content))
        {
            return Error.Validation("DocumentChunk.ContentEmpty", "Parça metni boş olamaz.");
        }

        if (tokenEstimate <= 0)
        {
            return Error.Validation("DocumentChunk.InvalidTokenEstimate", "Tahmini token sayısı pozitif olmalıdır.");
        }

        if (string.IsNullOrWhiteSpace(embeddingModel))
        {
            return Error.Validation("DocumentChunk.EmbeddingModelEmpty", "Embedding model adı boş olamaz.");
        }

        if (embedding.Length != ExpectedVectorDimensions)
        {
            return Error.Validation(
                "DocumentChunk.InvalidVectorDimensions",
                $"Embedding vektörü tam {ExpectedVectorDimensions} boyutlu olmalıdır (gelen: {embedding.Length}).");
        }

        string? normalizedSection = string.IsNullOrWhiteSpace(sectionTitle)
            ? null
            : sectionTitle.Trim();

        if (normalizedSection is not null && normalizedSection.Length > MaxSectionTitleLength)
        {
            normalizedSection = normalizedSection[..MaxSectionTitleLength];
        }

        return new DocumentChunk(
            id: id,
            documentId: documentId,
            chunkIndex: chunkIndex,
            pageNumber: pageNumber,
            sectionTitle: normalizedSection,
            content: content.Trim(),
            tokenEstimate: tokenEstimate,
            embeddingModel: embeddingModel.Trim(),
            embedding: embedding,
            createdAt: createdAt ?? DateTimeOffset.UtcNow);
    }
}