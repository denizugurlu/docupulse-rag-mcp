using Dapper;
using DocuPulse.Application.Abstractions;
using DocuPulse.Application.Contracts;
using Npgsql;
using Pgvector;

namespace DocuPulse.Infrastructure.Persistence;

public sealed class HybridSearchRepository : IHybridSearchRepository
{
    private readonly NpgsqlDataSource _dataSource;

    public HybridSearchRepository(NpgsqlDataSource dataSource)
    {
        _dataSource = dataSource;
    }

    public async Task<IReadOnlyList<RetrievedChunkDto>> SearchAsync(
        HybridSearchQuery query,
        CancellationToken cancellationToken = default)
    {
        const string enableIterativeScanSql = "SET LOCAL hnsw.iterative_scan = relaxed_order;";

        const string hybridRrfSql = """
            WITH vector_candidates AS (
                SELECT
                    c.id,
                    (1.0 - (c.embedding <=> @QueryEmbedding))::DOUBLE PRECISION AS cosine_similarity,
                    ROW_NUMBER() OVER (ORDER BY c.embedding <=> @QueryEmbedding ASC) AS vec_rank
                FROM document_chunks c
                INNER JOIN documents d ON d.id = c.document_id
                WHERE d.status = 'Ready'
                  AND c.embedding_model = @EmbeddingModel
                  AND (CAST(@DocumentId AS UUID) IS NULL OR c.document_id = CAST(@DocumentId AS UUID))
                  AND (CAST(@FileNamePattern AS TEXT) IS NULL OR d.file_name ILIKE CAST(@FileNamePattern AS TEXT) ESCAPE '\')
                  AND (CAST(@Tag AS TEXT) IS NULL OR CAST(@Tag AS TEXT) = ANY(d.tags))
                ORDER BY c.embedding <=> @QueryEmbedding ASC
                LIMIT @CandidateLimit
            ),
            fts_candidates AS (
                SELECT
                    c.id,
                    ts_rank_cd(c.search_vector, websearch_to_tsquery('simple', @QueryText))::DOUBLE PRECISION AS fts_rank_score,
                    ROW_NUMBER() OVER (
                        ORDER BY ts_rank_cd(c.search_vector, websearch_to_tsquery('simple', @QueryText)) DESC
                    ) AS fts_rank
                FROM document_chunks c
                INNER JOIN documents d ON d.id = c.document_id
                WHERE d.status = 'Ready'
                  AND c.embedding_model = @EmbeddingModel
                  AND c.search_vector @@ websearch_to_tsquery('simple', @QueryText)
                  AND (CAST(@DocumentId AS UUID) IS NULL OR c.document_id = CAST(@DocumentId AS UUID))
                  AND (CAST(@FileNamePattern AS TEXT) IS NULL OR d.file_name ILIKE CAST(@FileNamePattern AS TEXT) ESCAPE '\')
                  AND (CAST(@Tag AS TEXT) IS NULL OR CAST(@Tag AS TEXT) = ANY(d.tags))
                ORDER BY fts_rank_score DESC
                LIMIT @CandidateLimit
            ),
            fused AS (
                SELECT
                    COALESCE(v.id, f.id) AS chunk_id,
                    COALESCE(v.cosine_similarity, 0.0)::DOUBLE PRECISION AS cosine_similarity,
                    COALESCE(f.fts_rank_score, 0.0)::DOUBLE PRECISION AS fts_rank_score,
                    (
                        COALESCE(1.0::DOUBLE PRECISION / (@RrfK + v.vec_rank), 0.0) +
                        COALESCE(1.0::DOUBLE PRECISION / (@RrfK + f.fts_rank), 0.0)
                    )::DOUBLE PRECISION AS rrf_score
                FROM vector_candidates v
                FULL OUTER JOIN fts_candidates f ON v.id = f.id
            )
            SELECT
                c.id                 AS ChunkId,
                c.document_id        AS DocumentId,
                d.file_name          AS FileName,
                c.chunk_index        AS ChunkIndex,
                c.page_number        AS PageNumber,
                c.section_title      AS SectionTitle,
                c.content            AS Content,
                f.cosine_similarity  AS CosineSimilarity,
                f.fts_rank_score     AS FtsRankScore,
                f.rrf_score          AS RrfScore
            FROM fused f
            INNER JOIN document_chunks c ON c.id = f.chunk_id
            INNER JOIN documents d ON d.id = c.document_id
            WHERE (f.cosine_similarity >= @MinCosineSimilarity OR f.fts_rank_score > 0.0)
              AND f.rrf_score >= @MinRrfScore
            ORDER BY f.rrf_score DESC
            LIMIT @TopK;
            """;

        await using NpgsqlConnection conn = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction tx = await conn.BeginTransactionAsync(cancellationToken);

        // HNSW post-filtering altında eksik sonuç dönmemesi için yalnızca bu transaction'da iterative_scan aç
        await conn.ExecuteAsync(new CommandDefinition(
            enableIterativeScanSql,
            transaction: tx,
            cancellationToken: cancellationToken));

        IEnumerable<RetrievedChunkDto> rows = await conn.QueryAsync<RetrievedChunkDto>(
            new CommandDefinition(
                hybridRrfSql,
                new
                {
                    query.QueryText,
                    QueryEmbedding = new Vector(query.QueryEmbedding),
                    query.EmbeddingModel,
                    query.DocumentId,
                    query.FileNamePattern,
                    query.Tag,
                    query.CandidateLimit,
                    query.RrfK,
                    query.MinCosineSimilarity,
                    query.MinRrfScore,
                    query.TopK
                },
                transaction: tx,
                cancellationToken: cancellationToken));

        List<RetrievedChunkDto> result = rows.ToList();
        await tx.CommitAsync(cancellationToken);

        return result;
    }

    public async Task<IReadOnlyList<RetrievedChunkDto>> GetNeighborChunksAsync(
        IReadOnlyList<ChunkWindowKey> keys,
        CancellationToken cancellationToken = default)
    {
        if (keys.Count == 0)
        {
            return [];
        }

        const string sql = """
            WITH requested AS (
                SELECT *
                FROM UNNEST(@DocumentIds::uuid[], @ChunkIndexes::int[]) AS t(document_id, chunk_index)
            )
            SELECT
                c.id                  AS ChunkId,
                c.document_id         AS DocumentId,
                d.file_name           AS FileName,
                c.chunk_index         AS ChunkIndex,
                c.page_number         AS PageNumber,
                c.section_title       AS SectionTitle,
                c.content             AS Content,
                0.0::DOUBLE PRECISION AS CosineSimilarity,
                0.0::DOUBLE PRECISION AS FtsRankScore,
                0.0::DOUBLE PRECISION AS RrfScore
            FROM requested r
            INNER JOIN document_chunks c
                ON c.document_id = r.document_id
               AND c.chunk_index = r.chunk_index
            INNER JOIN documents d
                ON d.id = c.document_id
            WHERE d.status = 'Ready';
            """;

        Guid[] documentIds = keys.Select(k => k.DocumentId).ToArray();
        int[] chunkIndexes = keys.Select(k => k.ChunkIndex).ToArray();

        await using NpgsqlConnection conn = await _dataSource.OpenConnectionAsync(cancellationToken);
        IEnumerable<RetrievedChunkDto> rows = await conn.QueryAsync<RetrievedChunkDto>(
            new CommandDefinition(
                sql,
                new { DocumentIds = documentIds, ChunkIndexes = chunkIndexes },
                cancellationToken: cancellationToken));

        return rows.ToList();
    }
}