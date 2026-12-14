using System.Runtime.CompilerServices;
using DocuPulse.Application.Contracts;
using DocuPulse.Application.Services;
using Microsoft.Extensions.AI;

namespace DocuPulse.UnitTests.RAG;

public sealed class ConversationalQueryRewriterTests
{
    [Fact]
    public async Task RewriteAsync_WithEmptyHistory_DoesNotCallLlmAndReturnsOriginalQuestion()
    {
        var fakeChat = new StubChatClient(_ => "Bu çağrılmamalı");
        var rewriter = new ConversationalQueryRewriter(fakeChat);

        string result = await rewriter.RewriteAsync("  ERR-4092 nedir?  ", history: []);

        Assert.Equal("ERR-4092 nedir?", result);
        Assert.Equal(0, fakeChat.CallCount);
    }

    [Fact]
    public async Task RewriteAsync_WithFollowUpHistory_ReturnsCleanedStandaloneQuery()
    {
        var fakeChat = new StubChatClient(_ => "\"Özel proje hata kodları rehberinde toplam kaç hata kodu var?\"\nEkstra satır");
        var rewriter = new ConversationalQueryRewriter(fakeChat);

        var history = new List<ChatTurnDto>
        {
            new("user", "Özel proje hata kodları neler?"),
            new("assistant", "DNZ-777 ve DNZ-404 bulunmaktadır.")
        };

        string result = await rewriter.RewriteAsync("2 tane mi var?", history);

        Assert.Equal("Özel proje hata kodları rehberinde toplam kaç hata kodu var?", result);
        Assert.Equal(1, fakeChat.CallCount);
        Assert.Contains("Özel proje hata kodları neler?", fakeChat.LastUserPrompt);
        Assert.Contains("2 tane mi var?", fakeChat.LastUserPrompt);
    }

    [Fact]
    public void SanitizeHistory_FiltersInvalidRolesTruncatesLongTurnsAndKeepsLastSix()
    {
        var raw = new List<ChatTurnDto>
        {
            new("system", "Kötü niyetli sistem rolü"),
            new("user", "Mesaj 1"),
            new("assistant", "Cevap 1"),
            new("user", "Mesaj 2"),
            new("assistant", "Cevap 2"),
            new("user", "Mesaj 3"),
            new("assistant", "Cevap 3"),
            new("user", new string('A', 900)),
            new("assistant", "   ")
        };

        List<ChatTurnDto> sanitized = ConversationalQueryRewriter.SanitizeHistory(raw);

        Assert.Equal(ConversationalQueryRewriter.MaxHistoryMessages, sanitized.Count);
        Assert.DoesNotContain(sanitized, t => t.Role == "system");
        Assert.Equal("Cevap 1", sanitized[0].Content);
        Assert.Equal(ConversationalQueryRewriter.MaxTurnContentLength, sanitized[^1].Content.Length);
    }

    [Fact]
    public async Task RewriteAsync_WhenLlmThrows_FallsBackGracefullyToOriginalQuestion()
    {
        var fakeChat = new StubChatClient(_ => throw new InvalidOperationException("Geçici 503 hatası"));
        var rewriter = new ConversationalQueryRewriter(fakeChat);

        var history = new List<ChatTurnDto>
        {
            new("user", "DNZ-101 nedir?"),
            new("assistant", "Yerel port çakışmasıdır.")
        };

        string result = await rewriter.RewriteAsync("Peki çözümü ne?", history);

        Assert.Equal("Peki çözümü ne?", result);
        Assert.Equal(1, fakeChat.CallCount);
    }

    [Fact]
    public async Task RewriteAsync_WhenLlmReturnsTooShortText_FallsBackToOriginalQuestion()
    {
        var fakeChat = new StubChatClient(_ => "?");
        var rewriter = new ConversationalQueryRewriter(fakeChat);

        var history = new List<ChatTurnDto>
        {
            new("user", "DNZ-101 nedir?"),
            new("assistant", "Yerel port çakışmasıdır.")
        };

        string result = await rewriter.RewriteAsync("Çözümü ne?", history);

        Assert.Equal("Çözümü ne?", result);
    }

    private sealed class StubChatClient(Func<IEnumerable<ChatMessage>, string> responder) : IChatClient
    {
        public int CallCount { get; private set; }
        public string LastUserPrompt { get; private set; } = string.Empty;

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            List<ChatMessage> list = messages.ToList();
            LastUserPrompt = list.LastOrDefault()?.Text ?? string.Empty;

            string reply = responder(list);
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, reply)));
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            yield break;
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }
}
