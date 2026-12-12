using DocuPulse.Api.Endpoints;
using DocuPulse.Infrastructure;
using DocuPulse.Infrastructure.AI;
using DocuPulse.Infrastructure.Configuration;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

// Lokal geliştirmede repo kökündeki .env dosyasını yükle (Docker env'lerini ezmez)
EnvFileLoader.LoadIfPresent();

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

// Tüm AI, PostgreSQL pgvector, Parser, Chunker, Ingestion, Search ve RAG servislerini kaydet
builder.Services.AddDocuPulseServices(builder.Configuration);

WebApplication app = builder.Build();

app.MapGet("/", () => Results.Ok(new
{
    service = "DocuPulse.Api",
    status = "running"
}));

app.MapDocumentEndpoints();
app.MapSearchEndpoints();
app.MapChatStreamEndpoints();

// Yalnızca Development ortamında canlı Gemini/Ollama 768-dim bağlantı doğrulama ucu
if (app.Environment.IsDevelopment())
{
    app.MapGet("/dev/ai-check", async (
        IEmbeddingGenerator<string, Embedding<float>> embeddingGenerator,
        IChatClient chatClient,
        IOptions<AiOptions> aiOptions,
        CancellationToken cancellationToken) =>
    {
        AiOptions options = aiOptions.Value;

        GeneratedEmbeddings<Embedding<float>> embeddings = await embeddingGenerator.GenerateAsync(
            ["DocuPulse hibrit arama bağlantı testi"],
            cancellationToken: cancellationToken);

        ReadOnlyMemory<float> vector = embeddings[0].Vector;

        ChatResponse chatResponse = await chatClient.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "Sadece tek cümleyle Türkçe cevap ver: DocuPulse hazır mı?")],
            cancellationToken: cancellationToken);

        return Results.Ok(new
        {
            provider = options.Provider,
            chatModel = options.ChatModel,
            embeddingModel = options.EmbeddingModel,
            vectorDimensions = vector.Length,
            first3VectorValues = vector.Span[..3].ToArray(),
            chatReply = chatResponse.Text
        });
    });
}

app.Run();