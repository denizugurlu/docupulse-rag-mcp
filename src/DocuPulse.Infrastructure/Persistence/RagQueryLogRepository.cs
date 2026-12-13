using Dapper;
using DocuPulse.Application.Abstractions;
using DocuPulse.Domain.Entities;
using Npgsql;

namespace DocuPulse.Infrastructure.Persistence;

public sealed class RagQueryLogRepository : IRagQueryLogRepository
{
    private readonly NpgsqlDataSource _dataSource;

    public RagQueryLogRepository(NpgsqlDataSource dataSource)
    {
        _dataSource = dataSource;
    }

    public async Task InsertAsync(RagQueryLog log, CancellationToken cancellationToken = default)
    {
        const string sql = """
            INSERT INTO rag_query_logs (
                trace_id, source_channel, user_query, document_filter, tag_filter,
                cache_hit, cache_similarity, retrieved_chunk_count, top_rrf_score,
                status, ai_provider, chat_model, embedding_model,
                prompt_tokens, completion_tokens, latency_ms, created_at
            )
            VALUES (
                @TraceId, @SourceChannel, @UserQuery, @DocumentFilter, @TagFilter,
                @CacheHit, @CacheSimilarity, @RetrievedChunkCount, @TopRrfScore,
                @Status, @AiProvider, @ChatModel, @EmbeddingModel,
                @PromptTokens, @CompletionTokens, @LatencyMs, @CreatedAt
            );
            """;

        await using NpgsqlConnection conn = await _dataSource.OpenConnectionAsync(cancellationToken);
        await conn.ExecuteAsync(new CommandDefinition(
            sql,
            new
            {
                log.TraceId,
                SourceChannel = log.SourceChannel.ToString(),
                log.UserQuery,
                log.DocumentFilter,
                log.TagFilter,
                log.CacheHit,
                log.CacheSimilarity,
                log.RetrievedChunkCount,
                log.TopRrfScore,
                Status = log.Status.ToString(),
                log.AiProvider,
                log.ChatModel,
                log.EmbeddingModel,
                log.PromptTokens,
                log.CompletionTokens,
                log.LatencyMs,
                log.CreatedAt
            },
            cancellationToken: cancellationToken));
    }
}