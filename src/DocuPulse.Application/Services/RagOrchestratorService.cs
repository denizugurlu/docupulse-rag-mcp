using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using DocuPulse.Application.Abstractions;
using DocuPulse.Application.Contracts;
using DocuPulse.Application.Prompts;
using DocuPulse.Domain.Common;
using Microsoft.Extensions.AI;

namespace DocuPulse.Application.Services;

public sealed class RagOrchestratorService
{
    private readonly IEmbeddingGenerator<string, Embedding<float>> _embeddingGenerator;
    private readonly HybridSearchService _searchService;
    private readonly IChatClient _chatClient;
    private readonly IAiModelInfo _modelInfo;

    public RagOrchestratorService(
        IEmbeddingGenerator<string, Embedding<float>> embeddingGenerator,
        HybridSearchService searchService,
        IChatClient chatClient,
        IAiModelInfo modelInfo)
    {
        _embeddingGenerator = embeddingGenerator;
        _searchService = searchService;
        _chatClient = chatClient;
        _modelInfo = modelInfo;
    }

    public async IAsyncEnumerable<RagStreamEvent> StreamAnswerAsync(
        RagChatRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        Stopwatch stopwatch = Stopwatch.StartNew();
        string? traceId = Activity.Current?.TraceId.ToString();

        // 1. Soru uzunluğu doğrulaması
        if (string.IsNullOrWhiteSpace(request.Question))
        {
            yield return RagStreamEvent.FromError("Rag.QuestionEmpty", "Soru metni boş olamaz.");
            yield break;
        }

        string question = request.Question.Trim();
        if (question.Length < HybridSearchService.MinQueryLength || question.Length > HybridSearchService.MaxQueryLength)
        {
            yield return RagStreamEvent.FromError(
                "Rag.QuestionLengthInvalid",
                $"Soru {HybridSearchService.MinQueryLength} ile {HybridSearchService.MaxQueryLength} karakter arasında olmalıdır.");
            yield break;
        }

        // 2. Soru için 768 boyutlu embedding üret (Faz 6'da Redis Semantic Cache aynı vektörü kullanacak)
        GeneratedEmbeddings<Embedding<float>> embeddings = await _embeddingGenerator.GenerateAsync(
            [question],
            cancellationToken: cancellationToken);

        ReadOnlyMemory<float> queryVector = embeddings[0].Vector;

        // 3. Hybrid Search (pgvector HNSW + tsvector GIN + RRF)
        Result<IReadOnlyList<RetrievedChunkDto>> searchResult = await _searchService.SearchWithEmbeddingAsync(
            queryText: question,
            queryEmbedding: queryVector,
            topK: request.TopK,
            documentFilter: request.DocumentFilter,
            tagFilter: request.TagFilter,
            cancellationToken: cancellationToken);

        if (searchResult.IsFailure)
        {
            yield return RagStreamEvent.FromError(searchResult.Error.Code, searchResult.Error.Message);
            yield break;
        }

        IReadOnlyList<RetrievedChunkDto> chunks = searchResult.Value;

        // 4. Hiç kanıt parçası bulunamadıysa LLM'e hiç gitmeden anında güvenli Refusal dön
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

        // 5. XML karantina izolasyonlu prompt'u oluştur (Indirect Prompt Injection savunması)
        IReadOnlyList<ChatMessage> messages = RagPromptBuilder.BuildMessages(question, chunks);
        var chatOptions = new ChatOptions { Temperature = 0.1f };

        // 6. LLM'den cevabı kelime/parça bazında canlı akıt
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

        // 7. Model kendi içinde kanıt yetersizliği görüp Refusal döndüyse sahte kaynak iliştirme
        bool refused = fullAnswer
            .ToString()
            .Contains(RagPromptBuilder.RefusalMessage, StringComparison.OrdinalIgnoreCase);

        IReadOnlyList<CitationDto> citations = refused
            ? []
            : chunks.Select(CitationDto.FromRetrievedChunk).ToList();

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