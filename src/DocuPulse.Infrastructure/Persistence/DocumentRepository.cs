using Dapper;
using DocuPulse.Application.Abstractions;
using DocuPulse.Domain.Entities;
using DocuPulse.Domain.Enums;
using DocuPulse.Domain.ValueObjects;
using Npgsql;
using Pgvector;

namespace DocuPulse.Infrastructure.Persistence;

public sealed class DocumentRepository : IDocumentRepository
{
    private readonly NpgsqlDataSource _dataSource;

    public DocumentRepository(NpgsqlDataSource dataSource)
    {
        _dataSource = dataSource;
    }

    public async Task<Document?> FindByHashAndModelAsync(
        ContentHash contentSha256,
        string embeddingModel,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT
                id              AS Id,
                file_name       AS FileName,
                content_type    AS ContentType,
                file_size_bytes AS FileSizeBytes,
                content_sha256  AS ContentSha256,
                page_count      AS PageCount,
                chunk_count     AS ChunkCount,
                tags            AS Tags,
                embedding_model AS EmbeddingModel,
                status          AS Status,
                created_at      AS CreatedAt
            FROM documents
            WHERE content_sha256 = @ContentSha256
              AND embedding_model = @EmbeddingModel
            LIMIT 1;
            """;

        await using NpgsqlConnection conn = await _dataSource.OpenConnectionAsync(cancellationToken);
        DocumentRow? row = await conn.QuerySingleOrDefaultAsync<DocumentRow>(
            new CommandDefinition(
                sql,
                new { ContentSha256 = contentSha256.Value, EmbeddingModel = embeddingModel },
                cancellationToken: cancellationToken));

        return row is null ? null : MapToDomain(row);
    }

    public async Task<Document?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT
                id              AS Id,
                file_name       AS FileName,
                content_type    AS ContentType,
                file_size_bytes AS FileSizeBytes,
                content_sha256  AS ContentSha256,
                page_count      AS PageCount,
                chunk_count     AS ChunkCount,
                tags            AS Tags,
                embedding_model AS EmbeddingModel,
                status          AS Status,
                created_at      AS CreatedAt
            FROM documents
            WHERE id = @Id;
            """;

        await using NpgsqlConnection conn = await _dataSource.OpenConnectionAsync(cancellationToken);
        DocumentRow? row = await conn.QuerySingleOrDefaultAsync<DocumentRow>(
            new CommandDefinition(sql, new { Id = id }, cancellationToken: cancellationToken));

        return row is null ? null : MapToDomain(row);
    }

    public async Task<IReadOnlyList<Document>> ListAsync(CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT
                id              AS Id,
                file_name       AS FileName,
                content_type    AS ContentType,
                file_size_bytes AS FileSizeBytes,
                content_sha256  AS ContentSha256,
                page_count      AS PageCount,
                chunk_count     AS ChunkCount,
                tags            AS Tags,
                embedding_model AS EmbeddingModel,
                status          AS Status,
                created_at      AS CreatedAt
            FROM documents
            ORDER BY created_at DESC;
            """;

        await using NpgsqlConnection conn = await _dataSource.OpenConnectionAsync(cancellationToken);
        IEnumerable<DocumentRow> rows = await conn.QueryAsync<DocumentRow>(
            new CommandDefinition(sql, cancellationToken: cancellationToken));

        return rows.Select(MapToDomain).ToList();
    }

    public async Task<DocumentChunk?> GetChunkAsync(
        Guid documentId,
        int chunkIndex,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT
                id              AS Id,
                document_id     AS DocumentId,
                chunk_index     AS ChunkIndex,
                page_number     AS PageNumber,
                section_title   AS SectionTitle,
                content         AS Content,
                token_estimate  AS TokenEstimate,
                embedding_model AS EmbeddingModel,
                embedding       AS Embedding,
                created_at      AS CreatedAt
            FROM document_chunks
            WHERE document_id = @DocumentId
              AND chunk_index = @ChunkIndex
            LIMIT 1;
            """;

        await using NpgsqlConnection conn = await _dataSource.OpenConnectionAsync(cancellationToken);
        DocumentChunkRow? row = await conn.QuerySingleOrDefaultAsync<DocumentChunkRow>(
            new CommandDefinition(
                sql,
                new { DocumentId = documentId, ChunkIndex = chunkIndex },
                cancellationToken: cancellationToken));

        if (row is null)
        {
            return null;
        }

        return DocumentChunk.Create(
            documentId: row.DocumentId,
            chunkIndex: row.ChunkIndex,
            content: row.Content,
            tokenEstimate: row.TokenEstimate,
            embeddingModel: row.EmbeddingModel,
            embedding: row.Embedding.Memory,
            pageNumber: row.PageNumber,
            sectionTitle: row.SectionTitle,
            id: row.Id,
            createdAt: row.CreatedAt).Value;
    }

    public async Task SaveWithChunksAsync(
        Document document,
        IReadOnlyList<DocumentChunk> chunks,
        CancellationToken cancellationToken = default)
    {
        const string insertDocumentSql = """
            INSERT INTO documents (
                id, file_name, content_type, file_size_bytes, content_sha256,
                page_count, chunk_count, tags, embedding_model, status, created_at
            )
            VALUES (
                @Id, @FileName, @ContentType, @FileSizeBytes, @ContentSha256,
                @PageCount, @ChunkCount, @Tags, @EmbeddingModel, @Status, @CreatedAt
            );
            """;

        const string insertChunkSql = """
            INSERT INTO document_chunks (
                document_id, chunk_index, page_number, section_title,
                content, token_estimate, embedding_model, embedding, created_at
            )
            VALUES (
                @DocumentId, @ChunkIndex, @PageNumber, @SectionTitle,
                @Content, @TokenEstimate, @EmbeddingModel, @Embedding, @CreatedAt
            );
            """;

        await using NpgsqlConnection conn = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction tx = await conn.BeginTransactionAsync(cancellationToken);

        try
        {
            await conn.ExecuteAsync(new CommandDefinition(
                insertDocumentSql,
                new
                {
                    document.Id,
                    document.FileName,
                    document.ContentType,
                    document.FileSizeBytes,
                    ContentSha256 = document.ContentSha256.Value,
                    document.PageCount,
                    document.ChunkCount,
                    Tags = document.Tags.Select(t => t.Value).ToArray(),
                    document.EmbeddingModel,
                    Status = document.Status.ToString(),
                    document.CreatedAt
                },
                transaction: tx,
                cancellationToken: cancellationToken));

            var chunkParams = chunks.Select(c => new
            {
                c.DocumentId,
                c.ChunkIndex,
                c.PageNumber,
                c.SectionTitle,
                c.Content,
                c.TokenEstimate,
                c.EmbeddingModel,
                Embedding = new Vector(c.Embedding),
                c.CreatedAt
            });

            await conn.ExecuteAsync(new CommandDefinition(
                insertChunkSql,
                chunkParams,
                transaction: tx,
                cancellationToken: cancellationToken));

            await tx.CommitAsync(cancellationToken);
        }
        catch
        {
            await tx.RollbackAsync(cancellationToken);
            throw;
        }
    }

    public async Task InsertProcessingAsync(
        Document document,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            INSERT INTO documents (
                id, file_name, content_type, file_size_bytes, content_sha256,
                page_count, chunk_count, tags, embedding_model, status, created_at
            )
            VALUES (
                @Id, @FileName, @ContentType, @FileSizeBytes, @ContentSha256,
                @PageCount, @ChunkCount, @Tags, @EmbeddingModel, @Status, @CreatedAt
            );
            """;

        await using NpgsqlConnection conn = await _dataSource.OpenConnectionAsync(cancellationToken);
        await conn.ExecuteAsync(new CommandDefinition(
            sql,
            new
            {
                document.Id,
                document.FileName,
                document.ContentType,
                document.FileSizeBytes,
                ContentSha256 = document.ContentSha256.Value,
                document.PageCount,
                document.ChunkCount,
                Tags = document.Tags.Select(t => t.Value).ToArray(),
                document.EmbeddingModel,
                Status = document.Status.ToString(),
                document.CreatedAt
            },
            cancellationToken: cancellationToken));
    }

    public async Task<bool> CompleteProcessingAsync(
        Guid documentId,
        IReadOnlyList<DocumentChunk> chunks,
        CancellationToken cancellationToken = default)
    {
        const string updateDocumentSql = """
            UPDATE documents
            SET chunk_count = @ChunkCount,
                status = 'Ready'
            WHERE id = @Id;
            """;

        const string insertChunkSql = """
            INSERT INTO document_chunks (
                document_id, chunk_index, page_number, section_title,
                content, token_estimate, embedding_model, embedding, created_at
            )
            VALUES (
                @DocumentId, @ChunkIndex, @PageNumber, @SectionTitle,
                @Content, @TokenEstimate, @EmbeddingModel, @Embedding, @CreatedAt
            );
            """;

        await using NpgsqlConnection conn = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction tx = await conn.BeginTransactionAsync(cancellationToken);

        try
        {
            // İşlem sırasında belge silindiyse chunk eklemeden temizce vazgeç
            int updated = await conn.ExecuteAsync(new CommandDefinition(
                updateDocumentSql,
                new { Id = documentId, ChunkCount = chunks.Count },
                transaction: tx,
                cancellationToken: cancellationToken));

            if (updated == 0)
            {
                await tx.RollbackAsync(cancellationToken);
                return false;
            }

            var chunkParams = chunks.Select(c => new
            {
                c.DocumentId,
                c.ChunkIndex,
                c.PageNumber,
                c.SectionTitle,
                c.Content,
                c.TokenEstimate,
                c.EmbeddingModel,
                Embedding = new Vector(c.Embedding),
                c.CreatedAt
            });

            await conn.ExecuteAsync(new CommandDefinition(
                insertChunkSql,
                chunkParams,
                transaction: tx,
                cancellationToken: cancellationToken));

            await tx.CommitAsync(cancellationToken);
            return true;
        }
        catch
        {
            await tx.RollbackAsync(cancellationToken);
            throw;
        }
    }

    public async Task MarkFailedAsync(Guid documentId, CancellationToken cancellationToken = default)
    {
        const string sql = "UPDATE documents SET status = 'Failed' WHERE id = @Id;";

        await using NpgsqlConnection conn = await _dataSource.OpenConnectionAsync(cancellationToken);
        await conn.ExecuteAsync(new CommandDefinition(sql, new { Id = documentId }, cancellationToken: cancellationToken));
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        const string sql = "DELETE FROM documents WHERE id = @Id;";

        await using NpgsqlConnection conn = await _dataSource.OpenConnectionAsync(cancellationToken);
        int affected = await conn.ExecuteAsync(
            new CommandDefinition(sql, new { Id = id }, cancellationToken: cancellationToken));

        return affected > 0;
    }

    private static Document MapToDomain(DocumentRow row)
    {
        ContentHash hash = ContentHash.Create(row.ContentSha256).Value;
        List<DocumentTag> tags = (row.Tags ?? [])
            .Select(t => DocumentTag.Create(t))
            .Where(r => r.IsSuccess)
            .Select(r => r.Value)
            .ToList();

        DocumentStatus status = Enum.TryParse<DocumentStatus>(row.Status, ignoreCase: true, out DocumentStatus parsed)
            ? parsed
            : DocumentStatus.Ready;

        return Document.Rehydrate(
            id: row.Id,
            fileName: row.FileName,
            contentType: row.ContentType,
            fileSizeBytes: row.FileSizeBytes,
            contentSha256: hash,
            pageCount: row.PageCount,
            chunkCount: row.ChunkCount,
            tags: tags,
            embeddingModel: row.EmbeddingModel,
            status: status,
            createdAt: row.CreatedAt);
    }

    private sealed class DocumentRow
    {
        public Guid Id { get; init; }
        public string FileName { get; init; } = string.Empty;
        public string ContentType { get; init; } = string.Empty;
        public long FileSizeBytes { get; init; }
        public string ContentSha256 { get; init; } = string.Empty;
        public int PageCount { get; init; }
        public int ChunkCount { get; init; }
        public string[]? Tags { get; init; }
        public string EmbeddingModel { get; init; } = string.Empty;
        public string Status { get; init; } = string.Empty;
        public DateTimeOffset CreatedAt { get; init; }
    }

    private sealed class DocumentChunkRow
    {
        public long Id { get; init; }
        public Guid DocumentId { get; init; }
        public int ChunkIndex { get; init; }
        public int? PageNumber { get; init; }
        public string? SectionTitle { get; init; }
        public string Content { get; init; } = string.Empty;
        public int TokenEstimate { get; init; }
        public string EmbeddingModel { get; init; } = string.Empty;
        public Vector Embedding { get; init; } = null!;
        public DateTimeOffset CreatedAt { get; init; }
    }
}