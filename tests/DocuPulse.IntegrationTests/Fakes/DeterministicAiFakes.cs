using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using DocuPulse.Application.Abstractions;
using DocuPulse.Domain.Entities;
using DocuPulse.Infrastructure.Caching;
using Microsoft.Extensions.AI;

namespace DocuPulse.IntegrationTests.Fakes;

/// <summary>
/// Harici API'ye ihtiyaç duymadan kelime tabanlı, L2-normalize ve deterministik 768 boyutlu vektörler üretir.
/// Aynı/benzer kelimeleri içeren metinler yüksek Cosine Similarity (>= 0.94), ilgisiz metinler düşük skor alır.
/// </summary>
public sealed class DeterministicEmbeddingGenerator : IEmbeddingGenerator<string, Embedding<float>>
{
    public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
        IEnumerable<string> values,
        EmbeddingGenerationOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var results = new List<Embedding<float>>();
        foreach (string text in values)
        {
            results.Add(new Embedding<float>(Embed(text)));
        }

        return Task.FromResult(new GeneratedEmbeddings<Embedding<float>>(results));
    }

    public object? GetService(Type serviceType, object? serviceKey = null) => null;
    public void Dispose() { }

    private static float[] Embed(string text)
    {
        float[] raw = new float[DocumentChunk.ExpectedVectorDimensions];
        string[] tokens = text
            .ToLowerInvariant()
            .Split([' ', '\n', '\r', '\t', '.', ',', ':', ';', '!', '?', '(', ')', '[', ']', '#', '`', '"', '\''],
                StringSplitOptions.RemoveEmptyEntries);

        if (tokens.Length == 0)
        {
            raw[0] = 1.0f;
            return raw;
        }

        foreach (string token in tokens)
        {
            byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(token));
            int bucket = BitConverter.ToUInt16(hash, 0) % DocumentChunk.ExpectedVectorDimensions;
            float sign = (hash[2] & 1) == 0 ? 1.0f : -1.0f;
            raw[bucket] += sign;
        }

        return CosineSimilarityMath.Normalize(raw);
    }
}

public sealed class FakeChatClient : IChatClient
{
    public int CallCount { get; private set; }

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        CallCount++;
        return Task.FromResult(new ChatResponse(
            new ChatMessage(ChatRole.Assistant, "ERR-4092 geçici kota aşımı hatasıdır [api_error_codes.md, #Hata Kodları].")));
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        CallCount++;
        yield return new ChatResponseUpdate(ChatRole.Assistant, "ERR-4092 geçici kota aşımı hatasıdır ");
        await Task.Yield();
        yield return new ChatResponseUpdate(ChatRole.Assistant, "[api_error_codes.md, #Hata Kodları].");
        yield return new ChatResponseUpdate(
            ChatRole.Assistant,
            [new UsageContent(new UsageDetails { InputTokenCount = 120, OutputTokenCount = 24 })]);
    }

    public void ResetCallCount() => CallCount = 0;
    public object? GetService(Type serviceType, object? serviceKey = null) => null;
    public void Dispose() { }
}

public sealed class FakeAiModelInfo : IAiModelInfo
{
    public string Provider => "Fake";
    public string ChatModel => "fake-chat-1";
    public string EmbeddingModel => "deterministic-768";
    public int VectorDimensions => DocumentChunk.ExpectedVectorDimensions;
}