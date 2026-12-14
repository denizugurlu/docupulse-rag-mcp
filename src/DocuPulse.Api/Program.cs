using DocuPulse.Api.Background;
using DocuPulse.Api.Endpoints;
using DocuPulse.Api.Observability;
using DocuPulse.Api.Security;
using DocuPulse.Infrastructure;
using DocuPulse.Infrastructure.AI;
using DocuPulse.Infrastructure.Configuration;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

// Lokal geliştirmede repo kökündeki .env dosyasını yükle (Docker env'lerini ezmez)
EnvFileLoader.LoadIfPresent();

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

// 1. Observability: Serilog JSON + TraceId, OpenTelemetry (OTLP -> Aspire Dashboard) ve /health
builder.AddDocuPulseObservability();

// 2. Güvenlik: Sliding Window Rate Limiting ve opsiyonel X-Api-Key ayarları
builder.Services.AddDocuPulseRateLimiting();
builder.Services.Configure<SecurityOptions>(builder.Configuration.GetSection(SecurityOptions.SectionName));

// 3. Çekirdek DocuPulse servisleri (AI, pgvector, Redis Semantic Cache, Ingestion, Search, RAG)
builder.Services.AddDocuPulseServices(builder.Configuration);

// 4. Arka plan doküman indeksleme işçisi (Channel<T> + BackgroundService)
builder.Services.AddHostedService<DocumentIngestionWorker>();

WebApplication app = builder.Build();

app.UseDefaultFiles();
app.UseStaticFiles();
app.UseRateLimiter();

app.MapGet("/api/status", () => Results.Ok(new
{
    service = "DocuPulse.Api",
    status = "running"
}));

app.MapDocuPulseHealthChecks();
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