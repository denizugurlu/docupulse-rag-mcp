using DocuPulse.Domain.Entities;
using DocuPulse.Domain.ValueObjects;

namespace DocuPulse.Application.Abstractions;

public interface IDocumentRepository
{
    Task<Document?> FindByHashAndModelAsync(
        ContentHash contentSha256,
        string embeddingModel,
        CancellationToken cancellationToken = default);

    Task<Document?> GetByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Document>> ListAsync(
        CancellationToken cancellationToken = default);

    Task<DocumentChunk?> GetChunkAsync(
        Guid documentId,
        int chunkIndex,
        CancellationToken cancellationToken = default);

    Task SaveWithChunksAsync(
        Document document,
        IReadOnlyList<DocumentChunk> chunks,
        CancellationToken cancellationToken = default);

    Task InsertProcessingAsync(
        Document document,
        CancellationToken cancellationToken = default);

    Task<bool> CompleteProcessingAsync(
        Guid documentId,
        IReadOnlyList<DocumentChunk> chunks,
        CancellationToken cancellationToken = default);

    Task MarkFailedAsync(
        Guid documentId,
        CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(
        Guid id,
        CancellationToken cancellationToken = default);
}