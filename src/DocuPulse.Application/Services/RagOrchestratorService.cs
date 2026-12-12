using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using DocuPulse.Application.Abstractions;
using DocuPulse.Application.Contracts;
using DocuPulse.Application.Options;
using DocuPulse.Application.Prompts;
using DocuPulse.Domain.Common;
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

    public RagOrchestratorService(
        IEmbeddingGenerator<string, Embedding<float>> embeddingGenerator,
        ISemanticCacheService semanticCache,
        HybridSearchService searchService,
        IChatClient chatClient,
        IAiModelInfo modelInfo,
        RetrievalOptions? retrievalOptions = null)
    {
        _embeddingGenerator = embeddingGenerator;
        _semanticCache = semanticCache;
        _searchService = searchService;
        _chatClient = chatClient;
        _modelInfo = modelInfo;
        _retrievalOptions = retrievalOptions ?? new RetrievalOptions();
    }

    public async IAsyncEnumerable<RagStreamEvent> StreamAnswerAsync(
        RagChatRequest request,
        Action<bool>? onCacheEvaluated = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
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

        // 2. Soru için 768 boyutlu embedding üret (hem Redis Semantic Cache hem Hybrid Search aynı vektörü kullanır)
        GeneratedEmbeddings<Embedding<float>> embeddings = await _embeddingGenerator.GenerateAsync(
            [question],
            cancellationToken: cancellationToken);

        ReadOnlyMemory<float> queryVector = embeddings[0].Vector;

        // 3. Redis Semantic Cache araması (Cosine Similarity >= 0.94 ise LLM çağrısını tamamen atla!)
        var cacheScope = new SemanticCacheScope(
            EmbeddingModel: _modelInfo.EmbeddingModel,
            ChatModel: _modelInfo.ChatModel,
            TopK: effectiveTopK,
            DocumentFilter: request.DocumentFilter,
            TagFilter: request.TagFilter);

        SemanticCacheHit? cacheHit = await _semanticCache.TryGetAsync(queryVector, cacheScope, cancellationToken);
        if (cacheHit is not null)
        {
            onCacheEvaluated?.Invoke(true);
            stopwatch.Stop();

            yield return RagStreamEvent.FromToken(cacheHit.Answer);
            yield return RagStreamEvent.FromCitations(cacheHit.Citations);
            yield return RagStreamEvent.FromDone(new RagDoneMetadata(
                CacheHit: true,
                Refused: false,
                LatencyMs: (int)stopwatch.ElapsedMilliseconds,
                TraceId: traceId,
                Model: _modelInfo.ChatModel,
                PromptTokens: 0,
                CompletionTokens: 0));
            yield break;
        }

        onCacheEvaluated?.Invoke(false);

        // 4. Cache MISS -> Hybrid Search (pgvector HNSW + tsvector GIN + RRF)
        Result<IReadOnlyList<RetrievedChunkDto>> searchResult = await _searchService.SearchWithEmbeddingAsync(
            queryText: question,
            queryEmbedding: queryVector,
            topK: effectiveTopK,
            documentFilter: request.DocumentFilter,
            tagFilter: request.TagFilter,
            cancellationToken: cancellationToken);

        if (searchResult.IsFailure)
        {
            yield return RagStreamEvent.FromError(searchResult.Error.Code, searchResult.Error.Message);
            yield break;
        }

        IReadOnlyList<RetrievedChunkDto> chunks = searchResult.Value;

        // 5. Hiç kanıt parçası bulunamadıysa LLM'e hiç gitmeden hızlı Refusal dön
        if (chunks.Count == 0)
        {
            stopwatch.Stop();
            yield return RagStreamEvent.FromToken(RagPromptBuilder.RefusalMessage);
            yield return RagStreamEvent.FromCitations([]);
            yield return RagStreamEvent.FromDone(new RagDoneMetadata(
                CacheHit: false,
                Refused: true,
                LatencyMs: (int)stopwatch.ElapsedMilliseconds,
                TraceId: traceId,
                Model: _modelInfo.ChatModel,
                PromptTokens: 0,
                CompletionTokens: 0));
            yield break;
        }

        // 6. XML karantina izolasyonlu prompt'u oluştur (Indirect Prompt Injection savunması)
        IReadOnlyList<ChatMessage> messages = RagPromptBuilder.BuildMessages(question, chunks);
        var chatOptions = new ChatOptions { Temperature = 0.1f };

        // 7. LLM'den cevabı kelime/parça bazında canlı akıt
        var fullAnswer = new StringBuilder();
        int? promptTokens = null;
        int? completionTokens = null;

        await foreach (ChatResponseUpdate update in _chatClient.GetStreamingResponseAsync(
            messages,
            chatOptions,
            cancellationToken))
        {
            if (!string.IsNullOrEmpty(update.Text))
            {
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

        string finalAnswerText = fullAnswer.ToString();
        bool refused = finalAnswerText.Contains(RagPromptBuilder.RefusalMessage, StringComparison.OrdinalIgnoreCase);

        IReadOnlyList<CitationDto> citations = refused
            ? []
            : chunks.Select(CitationDto.FromRetrievedChunk).ToList();

        // 8. Yalnızca başarılı ve reddedilmemiş (refusal olmayan) yanıtları Redis Semantic Cache'e yaz
        if (!refused && !string.IsNullOrWhiteSpace(finalAnswerText))
        {
            await _semanticCache.SetAsync(queryVector, cacheScope, finalAnswerText, citations, cancellationToken);
        }

        stopwatch.Stop();

        yield return RagStreamEvent.FromCitations(citations);
        yield return RagStreamEvent.FromDone(new RagDoneMetadata(
            CacheHit: false,
            Refused: refused,
            LatencyMs: (int)stopwatch.ElapsedMilliseconds,
            TraceId: traceId,
            Model: _modelInfo.ChatModel,
            PromptTokens: promptTokens,
            CompletionTokens: completionTokens));
    }
}