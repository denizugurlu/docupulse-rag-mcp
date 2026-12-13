using System.Text;
using Dapper;
using DocuPulse.Application.Contracts;
using DocuPulse.Application.Options;
using DocuPulse.Application.Security;
using DocuPulse.Application.Services;
using DocuPulse.Domain.Common;
using DocuPulse.Domain.Entities;
using DocuPulse.Infrastructure.Caching;
using DocuPulse.Infrastructure.Parsing;
using DocuPulse.Infrastructure.Persistence;
using DocuPulse.IntegrationTests.Fakes;
using DocuPulse.IntegrationTests.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;

namespace DocuPulse.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class EndToEndRagIntegrationTests(IntegrationTestFixture fixture)
{
    private (
        DocumentIngestionService Ingestion,
        HybridSearchService Search,
        RagOrchestratorService Rag,
        DocumentRepository DocumentRepo,
        FakeChatClient ChatClient) CreateSystem()
    {
        var modelInfo = new FakeAiModelInfo();
        var embedder = new DeterministicEmbeddingGenerator();
        var chatClient = new FakeChatClient();

        var docRepo = new DocumentRepository(fixture.DataSource);
        var searchRepo = new HybridSearchRepository(fixture.DataSource);
        var queryLogRepo = new RagQueryLogRepository(fixture.DataSource);

        var cacheOptions = Options.Create(new SemanticCacheOptions
        {
            Enabled = true,
            SimilarityThreshold = 0.94,
            TtlHours = 1,
            MaxEntriesPerScope = 50
        });

        var semanticCache = new RedisSemanticCacheService(
            fixture.Redis,
            cacheOptions,
            NullLogger<RedisSemanticCacheService>.Instance);

        var retrievalOptions = new RetrievalOptions
        {
            CandidateLimit = 20,
            RrfK = 60,
            DefaultTopK = 5,
            MaxTopK = 15,
            MinCosineSimilarity = 0.15,
            MinRrfScore = 0.005
        };

        var ingestion = new DocumentIngestionService(
            new DocumentUploadValidator(),
            [new PdfPigDocumentParser(), new MarkdownDocumentParser()],
            new RecursiveTextChunker(),
            embedder,
            docRepo,
            semanticCache,
            modelInfo);

        var search = new HybridSearchService(embedder, searchRepo, modelInfo, retrievalOptions);
        var rag = new RagOrchestratorService(embedder, semanticCache, search, chatClient, modelInfo, retrievalOptions, queryLogRepo);

        return (ingestion, search, rag, docRepo, chatClient);
    }

    [Fact]
    public async Task Ingest_EnforcesSha256Idempotency_Persists768DimChunks_AndCascadesOnDelete()
    {
        await fixture.ResetStateAsync();
        var (ingestion, _, _, docRepo, _) = CreateSystem();

        byte[] content = Encoding.UTF8.GetBytes("# Hata Kodları\n\n`ERR-4092` ödeme sağlayıcısı kota aşımı hatasıdır.");

        // 1. İlk yükleme -> yeni kayıt
        Result<IngestDocumentResponse> first = await ingestion.IngestAsync(
            new IngestDocumentRequest("api_error_codes.md", content, ["api", "errors"]));

        Assert.True(first.IsSuccess);
        Assert.False(first.Value.AlreadyExists);
        Assert.Equal(1, first.Value.ChunkCount);

        DocumentChunk? savedChunk = await docRepo.GetChunkAsync(first.Value.Id, 0);
        Assert.NotNull(savedChunk);
        Assert.Equal(DocumentChunk.ExpectedVectorDimensions, savedChunk.Embedding.Length);
        Assert.Equal("Hata Kodları", savedChunk.SectionTitle);

        // 2. İkinci yükleme (aynı içerik) -> SHA-256 idempotency!
        Result<IngestDocumentResponse> duplicate = await ingestion.IngestAsync(
            new IngestDocumentRequest("kopya_isim.md", content, ["api"]));

        Assert.True(duplicate.IsSuccess);
        Assert.True(duplicate.Value.AlreadyExists);
        Assert.Equal(first.Value.Id, duplicate.Value.Id);

        // 3. Silme -> ON DELETE CASCADE ile chunk da silinmeli
        Result deleteResult = await ingestion.DeleteAsync(first.Value.Id);
        Assert.True(deleteResult.IsSuccess);
        Assert.Null(await docRepo.GetByIdAsync(first.Value.Id));
        Assert.Null(await docRepo.GetChunkAsync(first.Value.Id, 0));
    }

    [Fact]
    public async Task HybridSearch_CombinesPgvectorAndFtsRrf_AndRespectsDocumentAndTagFilters()
    {
        await fixture.ResetStateAsync();
        var (ingestion, search, _, _, _) = CreateSystem();

        await ingestion.IngestAsync(new IngestDocumentRequest(
            "api_error_codes.md",
            Encoding.UTF8.GetBytes("# Hata Kodları\n\nERR-4092 ödeme geçici kota aşımıdır. Exponential backoff uygulayın."),
            ["api"]));

        await ingestion.IngestAsync(new IngestDocumentRequest(
            "hr_policy.md",
            Encoding.UTF8.GetBytes("# İzin Politikası\n\nYıllık izin süresi çalışanlar için 14 iş günüdür."),
            ["hr"]));

        // 1. Tam hata kodu araması -> FTS + Vektör birleşimiyle api_error_codes.md 1. sırada!
        Result<HybridSearchResponse> errResult = await search.SearchAsync(new HybridSearchRequest("ERR-4092", TopK: 3));
        Assert.True(errResult.IsSuccess);
        Assert.NotEmpty(errResult.Value.Results);
        Assert.Equal("api_error_codes.md", errResult.Value.Results[0].FileName);
        Assert.True(errResult.Value.Results[0].FtsRankScore > 0);
        Assert.True(errResult.Value.Results[0].RrfScore > 0);

        // 2. Dosya adı filtresi (hnsw.iterative_scan + FileNamePattern)
        Result<HybridSearchResponse> filteredByName = await search.SearchAsync(
            new HybridSearchRequest("yıllık izin", TopK: 3, DocumentFilter: "hr_policy"));
        Assert.True(filteredByName.IsSuccess);
        Assert.Single(filteredByName.Value.Results);
        Assert.Equal("hr_policy.md", filteredByName.Value.Results[0].FileName);

        // 3. Etiket filtresi (@Tag = ANY(d.tags))
        Result<HybridSearchResponse> filteredByTag = await search.SearchAsync(
            new HybridSearchRequest("ERR-4092", TopK: 3, TagFilter: "hr"));
        Assert.True(filteredByTag.IsSuccess);
        Assert.Empty(filteredByTag.Value.Results);
    }

    [Fact]
    public async Task RagOrchestrator_HitsRedisSemanticCache_AndInvalidatesWhenNewDocumentIngested()
    {
        await fixture.ResetStateAsync();
        var (ingestion, _, rag, _, chatClient) = CreateSystem();

        await ingestion.IngestAsync(new IngestDocumentRequest(
            "api_error_codes.md",
            Encoding.UTF8.GetBytes("# Hata Kodları\n\nERR-4092 ödeme sağlayıcısı kota aşımı hatasıdır."),
            ["api"]));

        // 1. İlk soru -> MISS, LLM çağrılır (CallCount = 1), Redis'e yazılır
        RagDoneMetadata firstDone = await ConsumeRagAsync(rag, "ERR-4092 ödeme kota aşımı nedir?");
        Assert.False(firstDone.CacheHit);
        Assert.False(firstDone.Refused);
        Assert.Equal(1, chatClient.CallCount);

        // 2. Aynı/eşdeğer soru -> Redis HIT, LLM ÇAĞRILMAZ (CallCount hâlâ 1!), PromptTokens = 0!
        RagDoneMetadata secondDone = await ConsumeRagAsync(rag, "ERR-4092 ödeme kota aşımı nedir?");
        Assert.True(secondDone.CacheHit);
        Assert.Equal(0, secondDone.PromptTokens);
        Assert.Equal(1, chatClient.CallCount);

        // 3. Yeni doküman yükle -> Redis docupulse:cache:version INCR ile artar (invalidation!)
        await ingestion.IngestAsync(new IngestDocumentRequest(
            "new_policy.md",
            Encoding.UTF8.GetBytes("# Yeni Politika\n\nHaftada 3 gün uzaktan çalışma uygulanır."),
            ["hr"]));

        // 4. Aynı soruyu tekrar sor -> artık MISS ve LLM yeniden çağrılır (CallCount = 2)!
        RagDoneMetadata thirdDone = await ConsumeRagAsync(rag, "ERR-4092 ödeme kota aşımı nedir?");
        Assert.False(thirdDone.CacheHit);
        Assert.Equal(2, chatClient.CallCount);

        // 5. PostgreSQL rag_query_logs denetim tablosuna 3 satır yazılmış olmalı
        await using NpgsqlConnection conn = await fixture.DataSource.OpenConnectionAsync();
        int logCount = await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM rag_query_logs;");
        Assert.Equal(3, logCount);
    }

    [Fact]
    public async Task RagOrchestrator_RefusesWithoutCallingLlm_WhenNoDocumentsExist()
    {
        await fixture.ResetStateAsync();
        var (_, _, rag, _, chatClient) = CreateSystem();

        RagDoneMetadata done = await ConsumeRagAsync(rag, "2026 Formula 1 şampiyonu kimdir?");

        Assert.True(done.Refused);
        Assert.False(done.CacheHit);
        Assert.Equal(0, chatClient.CallCount);
    }

    private static async Task<RagDoneMetadata> ConsumeRagAsync(RagOrchestratorService rag, string question)
    {
        RagDoneMetadata? done = null;
        await foreach (RagStreamEvent ev in rag.StreamAnswerAsync(new RagChatRequest(question)))
        {
            if (ev.EventType == RagStreamEventType.Done)
            {
                done = ev.Done;
            }
        }

        Assert.NotNull(done);
        return done;
    }
}