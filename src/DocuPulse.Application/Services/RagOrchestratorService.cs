using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using DocuPulse.Application.Abstractions;
using DocuPulse.Application.Contracts;
using DocuPulse.Application.Observability;
using DocuPulse.Application.Options;
using DocuPulse.Application.Prompts;
using DocuPulse.Domain.Common;
using DocuPulse.Domain.Entities;
using DocuPulse.Domain.Enums;
using Microsoft.Extensions.AI;

namespace DocuPulse.Application.Services;

public sealed class RagOrchestratorService
{
    private readonly IEmbeddingGenerator<string, Embedding<float>> _embeddingGenerator;
    private readonly ISemanticCacheService _semanticCache;
    private readonly HybridSearchService _searchService;
    private readonly IChatClient _chatClient;
    private readonly IAiModelInfo _modelInfo;
    private readonly RetrievalOptions _retrievalOptions;
    private readonly IRagQueryLogRepository? _queryLogRepository;
    private readonly IQueryRewriter? _queryRewriter;
    private readonly NeighborChunkExpander? _neighborExpander;

    public RagOrchestratorService(
        IEmbeddingGenerator<string, Embedding<float>> embeddingGenerator,
        ISemanticCacheService semanticCache,
        HybridSearchService searchService,
        IChatClient chatClient,
        IAiModelInfo modelInfo,
        RetrievalOptions? retrievalOptions = null,
        IRagQueryLogRepository? queryLogRepository = null,
        IQueryRewriter? queryRewriter = null,
        NeighborChunkExpander? neighborExpander = null)
    {
        _embeddingGenerator = embeddingGenerator;
        _semanticCache = semanticCache;
        _searchService = searchService;
        _chatClient = chatClient;
        _modelInfo = modelInfo;
        _retrievalOptions = retrievalOptions ?? new RetrievalOptions();
        _queryLogRepository = queryLogRepository;
        _queryRewriter = queryRewriter;
        _neighborExpander = neighborExpander;
    }

    public async IAsyncEnumerable<RagStreamEvent> StreamAnswerAsync(
        RagChatRequest request,
        Action<bool>? onCacheEvaluated = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        using Activity? rootSpan = DocuPulseTelemetry.ActivitySource.StartActivity("rag.query");
        rootSpan?.SetTag("rag.channel", nameof(QueryChannel.Api));
        rootSpan?.SetTag("ai.provider", _modelInfo.Provider);
        rootSpan?.SetTag("ai.chat_model", _modelInfo.ChatModel);
        rootSpan?.SetTag("ai.embedding_model", _modelInfo.EmbeddingModel);

        Stopwatch stopwatch = Stopwatch.StartNew();
        string? traceId = Activity.Current?.TraceId.ToString();

        // 1. Soru uzunluğu doğrulaması
        if (string.IsNullOrWhiteSpace(request.Question))
        {
            onCacheEvaluated?.Invoke(false);
            yield return RagStreamEvent.FromError("Rag.QuestionEmpty", "Soru metni boş olamaz.");
            yield break;
        }

        string question = request.Question.Trim();
        if (question.Length < HybridSearchService.MinQueryLength || question.Length > HybridSearchService.MaxQueryLength)
        {
            onCacheEvaluated?.Invoke(false);
            yield return RagStreamEvent.FromError(
                "Rag.QuestionLengthInvalid",
                $"Soru {HybridSearchService.MinQueryLength} ile {HybridSearchService.MaxQueryLength} karakter arasında olmalıdır.");
            yield break;
        }

        int effectiveTopK = request.TopK ?? _retrievalOptions.DefaultTopK;
        (Guid? parsedDocId, _) = HybridSearchService.ResolveDocumentFilter(request.DocumentFilter);

        // 1.5. Opsiyonel Conversational Query Rewriting (yalnızca sohbet geçmişi varsa çalışır)
        string effectiveQuestion = question;
        string? rewrittenQuery = null;

        if (_queryRewriter is not null && request.History is { Count: > 0 })
        {
            using Activity? rewriteSpan = DocuPulseTelemetry.ActivitySource.StartActivity("rag.query.rewrite");
            rewriteSpan?.SetTag("rag.history_turns", request.History.Count);

            string rewritten = await _queryRewriter.RewriteAsync(question, request.History, cancellationToken);
            bool didRewrite = !string.Equals(rewritten, question, StringComparison.OrdinalIgnoreCase);

            rewriteSpan?.SetTag("rag.query_rewritten", didRewrite);
            rootSpan?.SetTag("rag.query_rewritten", didRewrite);

            if (!string.IsNullOrWhiteSpace(rewritten))
            {
                effectiveQuestion = rewritten;
                if (didRewrite)
                {
                    rewrittenQuery = rewritten;
                }
            }
        }

        // 2. Span 1: 768 boyutlu soru embedding üretimi
        ReadOnlyMemory<float> queryVector;
        using (Activity? embedSpan = DocuPulseTelemetry.ActivitySource.StartActivity("rag.embedding.generate"))
        {
            embedSpan?.SetTag("ai.embedding_model", _modelInfo.EmbeddingModel);
            embedSpan?.SetTag("ai.vector_dimensions", _modelInfo.VectorDimensions);

            GeneratedEmbeddings<Embedding<float>> embeddings = await _embeddingGenerator.GenerateAsync(
                [effectiveQuestion],
                cancellationToken: cancellationToken);

            queryVector = embeddings[0].Vector;
        }

        // 3. Span 2: Redis Semantic Cache araması (>= 0.94)
        var cacheScope = new SemanticCacheScope(
            EmbeddingModel: _modelInfo.EmbeddingModel,
            ChatModel: _modelInfo.ChatModel,
            TopK: effectiveTopK,
            DocumentFilter: request.DocumentFilter,
            TagFilter: request.TagFilter);

        SemanticCacheHit? cacheHit;
        using (Activity? cacheSpan = DocuPulseTelemetry.ActivitySource.StartActivity("rag.cache.lookup"))
        {
            cacheHit = await _semanticCache.TryGetAsync(queryVector, cacheScope, cancellationToken);
            cacheSpan?.SetTag("cache.hit", cacheHit is not null);
            if (cacheHit is not null)
            {
                cacheSpan?.SetTag("cache.similarity", Math.Round(cacheHit.Similarity, 4));
            }
        }

        if (cacheHit is not null)
        {
            onCacheEvaluated?.Invoke(true);
            stopwatch.Stop();
            int hitLatencyMs = (int)stopwatch.ElapsedMilliseconds;

            rootSpan?.SetTag("cache.hit", true);
            rootSpan?.SetTag("rag.refused", false);

            DocuPulseTelemetry.RecordQueryOutcome(
                channel: nameof(QueryChannel.Api),
                status: nameof(RagQueryStatus.CacheHit),
                provider: _modelInfo.Provider,
                cacheHit: true,
                latencyMs: hitLatencyMs,
                promptTokens: 0,
                completionTokens: 0);

            await TryWriteAuditLogAsync(new RagQueryLog
            {
                TraceId = traceId,
                SourceChannel = QueryChannel.Api,
                UserQuery = effectiveQuestion,
                DocumentFilter = parsedDocId,
                TagFilter = request.TagFilter,
                CacheHit = true,
                CacheSimilarity = cacheHit.Similarity,
                RetrievedChunkCount = cacheHit.Citations.Count,
                TopRrfScore = cacheHit.Citations.Count > 0 ? cacheHit.Citations.Max(c => c.RrfScore) : null,
                Status = RagQueryStatus.CacheHit,
                AiProvider = _modelInfo.Provider,
                ChatModel = _modelInfo.ChatModel,
                EmbeddingModel = _modelInfo.EmbeddingModel,
                PromptTokens = 0,
                CompletionTokens = 0,
                LatencyMs = hitLatencyMs
            }, cancellationToken);

            yield return RagStreamEvent.FromToken(cacheHit.Answer);
            yield return RagStreamEvent.FromCitations(cacheHit.Citations);
            yield return RagStreamEvent.FromDone(new RagDoneMetadata(
                CacheHit: true,
                Refused: false,
                LatencyMs: hitLatencyMs,
                TraceId: traceId,
                Model: _modelInfo.ChatModel,
                PromptTokens: 0,
                CompletionTokens: 0,
                RewrittenQuery: rewrittenQuery));
            yield break;
        }

        onCacheEvaluated?.Invoke(false);
        rootSpan?.SetTag("cache.hit", false);

        // 4. Span 3: Hybrid Search (pgvector HNSW + tsvector GIN + RRF)
        Result<IReadOnlyList<RetrievedChunkDto>> searchResult;
        using (Activity? searchSpan = DocuPulseTelemetry.ActivitySource.StartActivity("rag.search.hybrid_rrf"))
        {
            searchSpan?.SetTag("retrieval.candidate_limit", _retrievalOptions.CandidateLimit);
            searchSpan?.SetTag("retrieval.rrf_k", _retrievalOptions.RrfK);
            searchSpan?.SetTag("retrieval.top_k", effectiveTopK);

            searchResult = await _searchService.SearchWithEmbeddingAsync(
                queryText: effectiveQuestion,
                queryEmbedding: queryVector,
                topK: effectiveTopK,
                documentFilter: request.DocumentFilter,
                tagFilter: request.TagFilter,
                cancellationToken: cancellationToken);

            if (searchResult.IsSuccess)
            {
                searchSpan?.SetTag("retrieval.returned_chunks", searchResult.Value.Count);
                if (searchResult.Value.Count > 0)
                {
                    searchSpan?.SetTag("retrieval.top_rrf_score", Math.Round(searchResult.Value[0].RrfScore, 5));
                }
            }
        }

        if (searchResult.IsFailure)
        {
            stopwatch.Stop();
            DocuPulseTelemetry.RecordQueryOutcome(
                nameof(QueryChannel.Api), nameof(RagQueryStatus.Failed), _modelInfo.Provider,
                cacheHit: false, stopwatch.ElapsedMilliseconds, null, null);

            yield return RagStreamEvent.FromError(searchResult.Error.Code, searchResult.Error.Message);
            yield break;
        }

        IReadOnlyList<RetrievedChunkDto> chunks = searchResult.Value;
        double? topRrfScore = chunks.Count > 0 ? chunks[0].RrfScore : null;

        // 5. Hiç kanıt parçası bulunamadıysa LLM'e hiç gitmeden hızlı Refusal dön
        if (chunks.Count == 0)
        {
            stopwatch.Stop();
            int fastRefusalMs = (int)stopwatch.ElapsedMilliseconds;
            rootSpan?.SetTag("rag.refused", true);

            DocuPulseTelemetry.RecordQueryOutcome(
                nameof(QueryChannel.Api), nameof(RagQueryStatus.Refused), _modelInfo.Provider,
                cacheHit: false, fastRefusalMs, 0, 0);

            await TryWriteAuditLogAsync(new RagQueryLog
            {
                TraceId = traceId,
                SourceChannel = QueryChannel.Api,
                UserQuery = effectiveQuestion,
                DocumentFilter = parsedDocId,
                TagFilter = request.TagFilter,
                CacheHit = false,
                RetrievedChunkCount = 0,
                TopRrfScore = null,
                Status = RagQueryStatus.Refused,
                AiProvider = _modelInfo.Provider,
                ChatModel = _modelInfo.ChatModel,
                EmbeddingModel = _modelInfo.EmbeddingModel,
                PromptTokens = 0,
                CompletionTokens = 0,
                LatencyMs = fastRefusalMs
            }, cancellationToken);

            yield return RagStreamEvent.FromToken(RagPromptBuilder.RefusalMessage);
            yield return RagStreamEvent.FromCitations([]);
            yield return RagStreamEvent.FromDone(new RagDoneMetadata(
                CacheHit: false,
                Refused: true,
                LatencyMs: fastRefusalMs,
                TraceId: traceId,
                Model: _modelInfo.ChatModel,
                PromptTokens: 0,
                CompletionTokens: 0,
                RewrittenQuery: rewrittenQuery));
            yield break;
        }

        // 5.5. Small-to-Big komşu parça genişletmesi (±NeighborWindow komşuları tek batch sorguda ekle)
        IReadOnlyList<RetrievedChunkDto> promptChunks = chunks;
        if (_neighborExpander is not null && _retrievalOptions.NeighborWindow > 0)
        {
            using Activity? expandSpan = DocuPulseTelemetry.ActivitySource.StartActivity("rag.search.neighbor_expand");
            expandSpan?.SetTag("retrieval.neighbor_window", _retrievalOptions.NeighborWindow);
            expandSpan?.SetTag("retrieval.primary_chunks", chunks.Count);

            promptChunks = await _neighborExpander.ExpandAsync(chunks, cancellationToken);

            expandSpan?.SetTag("retrieval.expanded_chunks", promptChunks.Count);
            expandSpan?.SetTag("retrieval.added_neighbors", Math.Max(0, promptChunks.Count - chunks.Count));
        }

        // 6. XML karantina izolasyonlu prompt + Span 4: LLM Streaming
        IReadOnlyList<ChatMessage> messages = RagPromptBuilder.BuildMessages(effectiveQuestion, promptChunks);
        var chatOptions = new ChatOptions { Temperature = 0.1f };

        var fullAnswer = new StringBuilder();
        int? promptTokens = null;
        int? completionTokens = null;

        using (Activity? llmSpan = DocuPulseTelemetry.ActivitySource.StartActivity("rag.llm.stream"))
        {
            llmSpan?.SetTag("ai.chat_model", _modelInfo.ChatModel);
            Stopwatch llmWatch = Stopwatch.StartNew();
            bool recordedTtft = false;

            await foreach (ChatResponseUpdate update in _chatClient.GetStreamingResponseAsync(
                messages,
                chatOptions,
                cancellationToken))
            {
                if (!string.IsNullOrEmpty(update.Text))
                {
                    if (!recordedTtft)
                    {
                        llmSpan?.SetTag("llm.ttft_ms", llmWatch.ElapsedMilliseconds);
                        recordedTtft = true;
                    }

                    fullAnswer.Append(update.Text);
                    yield return RagStreamEvent.FromToken(update.Text);
                }

                foreach (AIContent content in update.Contents)
                {
                    if (content is UsageContent usage)
                    {
                        if (usage.Details.InputTokenCount.HasValue)
                        {
                            promptTokens = (int)usage.Details.InputTokenCount.Value;
                        }

                        if (usage.Details.OutputTokenCount.HasValue)
                        {
                            completionTokens = (int)usage.Details.OutputTokenCount.Value;
                        }
                    }
                }
            }

            if (promptTokens.HasValue)
            {
                llmSpan?.SetTag("llm.prompt_tokens", promptTokens.Value);
            }

            if (completionTokens.HasValue)
            {
                llmSpan?.SetTag("llm.completion_tokens", completionTokens.Value);
            }
        }

        string finalAnswerText = fullAnswer.ToString();
        bool refused = finalAnswerText.Contains(RagPromptBuilder.RefusalMessage, StringComparison.OrdinalIgnoreCase);

        IReadOnlyList<CitationDto> citations = refused
            ? []
            : promptChunks.Select(CitationDto.FromRetrievedChunk).ToList();

        if (!refused && !string.IsNullOrWhiteSpace(finalAnswerText))
        {
            await _semanticCache.SetAsync(queryVector, cacheScope, finalAnswerText, citations, cancellationToken);
        }

        stopwatch.Stop();
        int totalLatencyMs = (int)stopwatch.ElapsedMilliseconds;
        RagQueryStatus finalStatus = refused ? RagQueryStatus.Refused : RagQueryStatus.Success;

        rootSpan?.SetTag("rag.refused", refused);

        DocuPulseTelemetry.RecordQueryOutcome(
            channel: nameof(QueryChannel.Api),
            status: finalStatus.ToString(),
            provider: _modelInfo.Provider,
            cacheHit: false,
            latencyMs: totalLatencyMs,
            promptTokens: promptTokens,
            completionTokens: completionTokens);

        await TryWriteAuditLogAsync(new RagQueryLog
        {
            TraceId = traceId,
            SourceChannel = QueryChannel.Api,
            UserQuery = question,
            DocumentFilter = parsedDocId,
            TagFilter = request.TagFilter,
            CacheHit = false,
            RetrievedChunkCount = chunks.Count,
            TopRrfScore = topRrfScore,
            Status = finalStatus,
            AiProvider = _modelInfo.Provider,
            ChatModel = _modelInfo.ChatModel,
            EmbeddingModel = _modelInfo.EmbeddingModel,
            PromptTokens = promptTokens,
            CompletionTokens = completionTokens,
            LatencyMs = totalLatencyMs
        }, cancellationToken);

        yield return RagStreamEvent.FromCitations(citations);
        yield return RagStreamEvent.FromDone(new RagDoneMetadata(
            CacheHit: false,
            Refused: refused,
            LatencyMs: totalLatencyMs,
            TraceId: traceId,
            Model: _modelInfo.ChatModel,
            PromptTokens: promptTokens,
            CompletionTokens: completionTokens,
            RewrittenQuery: rewrittenQuery));
    }

    private async Task TryWriteAuditLogAsync(RagQueryLog log, CancellationToken cancellationToken)
    {
        if (_queryLogRepository is null)
        {
            return;
        }

        try
        {
            await _queryLogRepository.InsertAsync(log, cancellationToken);
        }
        catch
        {
            // Denetim tablosu yazımındaki geçici bir arıza kullanıcının RAG cevabını bozmamalı
        }
    }
}