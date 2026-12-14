using System.Net;
using System.Runtime.CompilerServices;
using DocuPulse.Domain.Entities;
using DocuPulse.Infrastructure.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;

namespace DocuPulse.UnitTests.AI;

public sealed class RetryingChatClientTests
{
    [Fact]
    public async Task GetResponseAsync_RetriesOn429_AndSucceedsOnThirdAttempt()
    {
        var recordedDelays = new List<TimeSpan>();
        var fakeInner = new FakeFlakyChatClient(failuresBeforeSuccess: 2, HttpStatusCode.TooManyRequests);

        var sut = new RetryingChatClient(
            fakeInner,
            maxRetryAttempts: 3,
            baseDelayMs: 100,
            NullLogger<RetryingChatClient>.Instance,
            delayAsync: (delay, _) =>
            {
                recordedDelays.Add(delay);
                return Task.CompletedTask;
            });

        ChatResponse response = await sut.GetResponseAsync([new ChatMessage(ChatRole.User, "Merhaba")]);

        Assert.Equal("Başarılı yanıt", response.Text);
        Assert.Equal(3, fakeInner.CallCount);
        Assert.Equal(2, recordedDelays.Count);
        // 1. bekleme >= 100ms, 2. bekleme >= 200ms (Exponential Backoff)
        Assert.True(recordedDelays[0].TotalMilliseconds >= 100);
        Assert.True(recordedDelays[1].TotalMilliseconds >= 200);
    }

    [Fact]
    public async Task GetResponseAsync_DoesNotRetry_On401Unauthorized()
    {
        var recordedDelays = new List<TimeSpan>();
        var fakeInner = new FakeFlakyChatClient(failuresBeforeSuccess: 5, HttpStatusCode.Unauthorized);

        var sut = new RetryingChatClient(
            fakeInner,
            maxRetryAttempts: 3,
            baseDelayMs: 100,
            NullLogger<RetryingChatClient>.Instance,
            delayAsync: (delay, _) =>
            {
                recordedDelays.Add(delay);
                return Task.CompletedTask;
            });

        HttpRequestException ex = await Assert.ThrowsAsync<HttpRequestException>(() =>
            sut.GetResponseAsync([new ChatMessage(ChatRole.User, "Test")]));

        Assert.Equal(HttpStatusCode.Unauthorized, ex.StatusCode);
        Assert.Equal(1, fakeInner.CallCount);
        Assert.Empty(recordedDelays);
    }

    [Fact]
    public async Task GetResponseAsync_Throws_WhenMaxRetriesExhausted()
    {
        var recordedDelays = new List<TimeSpan>();
        var fakeInner = new FakeFlakyChatClient(failuresBeforeSuccess: 10, HttpStatusCode.ServiceUnavailable);

        var sut = new RetryingChatClient(
            fakeInner,
            maxRetryAttempts: 3,
            baseDelayMs: 100,
            NullLogger<RetryingChatClient>.Instance,
            delayAsync: (delay, _) =>
            {
                recordedDelays.Add(delay);
                return Task.CompletedTask;
            });

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            sut.GetResponseAsync([new ChatMessage(ChatRole.User, "Test")]));

        // 1 ilk deneme + 3 retry = 4 çağrı
        Assert.Equal(4, fakeInner.CallCount);
        Assert.Equal(3, recordedDelays.Count);
    }

    [Fact]
    public async Task GetStreamingResponseAsync_RetriesBeforeFirstToken_AndStreamsAllTokens()
    {
        var recordedDelays = new List<TimeSpan>();
        var fakeInner = new FakeFlakyChatClient(failuresBeforeSuccess: 1, HttpStatusCode.ServiceUnavailable);

        var sut = new RetryingChatClient(
            fakeInner,
            maxRetryAttempts: 3,
            baseDelayMs: 100,
            NullLogger<RetryingChatClient>.Instance,
            delayAsync: (delay, _) =>
            {
                recordedDelays.Add(delay);
                return Task.CompletedTask;
            });

        var tokens = new List<string>();
        await foreach (ChatResponseUpdate update in sut.GetStreamingResponseAsync([new ChatMessage(ChatRole.User, "Akış")]))
        {
            if (!string.IsNullOrEmpty(update.Text))
            {
                tokens.Add(update.Text);
            }
        }

        Assert.Equal(["Merhaba ", "DocuPulse!"], tokens);
        Assert.Equal(2, fakeInner.CallCount);
        Assert.Single(recordedDelays);
    }

    [Fact]
    public async Task RetryingEmbeddingGenerator_RetriesOn503_AndReturns768DimVector()
    {
        var recordedDelays = new List<TimeSpan>();
        var fakeInner = new FakeFlakyEmbeddingGenerator(failuresBeforeSuccess: 2, HttpStatusCode.ServiceUnavailable);

        var sut = new RetryingEmbeddingGenerator(
            fakeInner,
            maxRetryAttempts: 3,
            baseDelayMs: 100,
            NullLogger<RetryingEmbeddingGenerator>.Instance,
            delayAsync: (delay, _) =>
            {
                recordedDelays.Add(delay);
                return Task.CompletedTask;
            });

        GeneratedEmbeddings<Embedding<float>> result = await sut.GenerateAsync(["ERR-4092 nedir?"]);

        Assert.Single(result);
        Assert.Equal(DocumentChunk.ExpectedVectorDimensions, result[0].Vector.Length);
        Assert.Equal(3, fakeInner.CallCount);
        Assert.Equal(2, recordedDelays.Count);
    }

    [Fact]
    public async Task RetryingEmbeddingGenerator_RespectsGeminiQuotaRetryDelayHint()
    {
        var recordedDelays = new List<TimeSpan>();
        var fakeInner = new FakeQuotaEmbeddingGenerator(failuresBeforeSuccess: 1);

        var sut = new RetryingEmbeddingGenerator(
            fakeInner,
            maxRetryAttempts: 3,
            baseDelayMs: 100,
            NullLogger<RetryingEmbeddingGenerator>.Instance,
            delayAsync: (delay, _) =>
            {
                recordedDelays.Add(delay);
                return Task.CompletedTask;
            });

        GeneratedEmbeddings<Embedding<float>> result = await sut.GenerateAsync(["Büyük PDF parçası"]);

        Assert.Single(result);
        Assert.Equal(2, fakeInner.CallCount);
        Assert.Single(recordedDelays);
        // Sunucu 9.56s bekle dediğinde (+1s tampon) en az 10 saniye beklemeli
        Assert.True(recordedDelays[0].TotalSeconds >= 10.0);
    }

    private sealed class FakeFlakyChatClient(int failuresBeforeSuccess, HttpStatusCode errorStatus) : IChatClient
    {
        public int CallCount { get; private set; }

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            if (CallCount <= failuresBeforeSuccess)
            {
                throw new HttpRequestException("Simüle edilmiş geçici hata", inner: null, statusCode: errorStatus);
            }

            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "Başarılı yanıt")));
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            CallCount++;
            if (CallCount <= failuresBeforeSuccess)
            {
                throw new HttpRequestException("Simüle edilmiş streaming hatası", inner: null, statusCode: errorStatus);
            }

            yield return new ChatResponseUpdate(ChatRole.Assistant, "Merhaba ");
            await Task.Yield();
            yield return new ChatResponseUpdate(ChatRole.Assistant, "DocuPulse!");
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class FakeFlakyEmbeddingGenerator(int failuresBeforeSuccess, HttpStatusCode errorStatus)
        : IEmbeddingGenerator<string, Embedding<float>>
    {
        public int CallCount { get; private set; }

        public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
            IEnumerable<string> values,
            EmbeddingGenerationOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            if (CallCount <= failuresBeforeSuccess)
            {
                throw new HttpRequestException("Simüle edilmiş embedding hatası", inner: null, statusCode: errorStatus);
            }

            var embeddings = values
                .Select(_ => new Embedding<float>(new float[DocumentChunk.ExpectedVectorDimensions]))
                .ToList();

            return Task.FromResult(new GeneratedEmbeddings<Embedding<float>>(embeddings));
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class FakeQuotaEmbeddingGenerator(int failuresBeforeSuccess)
        : IEmbeddingGenerator<string, Embedding<float>>
    {
        public int CallCount { get; private set; }

        public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
            IEnumerable<string> values,
            EmbeddingGenerationOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            if (CallCount <= failuresBeforeSuccess)
            {
                throw new ClientError(
                    "You exceeded your current quota. Quota exceeded for metric: embed_content_free_tier_tokens. Please retry in 9.56s. {\"retryDelay\":\"9s\"}");
            }

            var embeddings = values
                .Select(_ => new Embedding<float>(new float[DocumentChunk.ExpectedVectorDimensions]))
                .ToList();

            return Task.FromResult(new GeneratedEmbeddings<Embedding<float>>(embeddings));
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class ClientError(string message) : Exception(message);
}