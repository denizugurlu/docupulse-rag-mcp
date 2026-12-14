using Dapper;
using DocuPulse.Application.Abstractions;
using DocuPulse.Application.Options;
using DocuPulse.Application.Security;
using DocuPulse.Application.Services;
using DocuPulse.Infrastructure.AI;
using DocuPulse.Infrastructure.Background;
using DocuPulse.Infrastructure.Caching;
using DocuPulse.Infrastructure.Parsing;
using DocuPulse.Infrastructure.Persistence;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;
using Pgvector;
using Pgvector.Dapper;
using StackExchange.Redis;

namespace DocuPulse.Infrastructure;

public static class DependencyInjection
{
    private static int _dapperTypeHandlersRegistered;

    public static IServiceCollection AddDocuPulseServices(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        RegisterDapperTypeHandlersOnce();

        // 1. Options (Fail-Fast ValidateOnStart)
        services
            .AddOptions<ChunkingOptions>()
            .Bind(configuration.GetSection(ChunkingOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services
            .AddOptions<RetrievalOptions>()
            .Bind(configuration.GetSection(RetrievalOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services
            .AddOptions<SemanticCacheOptions>()
            .Bind(configuration.GetSection(SemanticCacheOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services
            .AddOptions<DatabaseOptions>()
            .Bind(configuration.GetSection(DatabaseOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services
            .AddOptions<RedisOptions>()
            .Bind(configuration.GetSection(RedisOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        // 2. AI & Embedding katmanı (Gemini <-> Ollama + Retry + Logging)
        services.AddDocuPulseAi(configuration);
        services.AddSingleton<IAiModelInfo, OptionsAiModelInfo>();

        // 3. PostgreSQL + pgvector NpgsqlDataSource (bağlantı havuzu)
        services.AddSingleton(sp =>
        {
            DatabaseOptions dbOptions = sp.GetRequiredService<IOptions<DatabaseOptions>>().Value;
            var dataSourceBuilder = new NpgsqlDataSourceBuilder(dbOptions.ConnectionString);
            dataSourceBuilder.UseVector();
            return dataSourceBuilder.Build();
        });

        // 4. Redis 7 IConnectionMultiplexer & Semantic Cache
        services.AddSingleton<IConnectionMultiplexer>(sp =>
        {
            RedisOptions redisOptions = sp.GetRequiredService<IOptions<RedisOptions>>().Value;
            ConfigurationOptions config = ConfigurationOptions.Parse(redisOptions.ConnectionString);
            config.AbortOnConnectFail = false;
            return ConnectionMultiplexer.Connect(config);
        });
        services.AddSingleton<ISemanticCacheService, RedisSemanticCacheService>();

        // 5. Persistence & Document Parsers
        services.AddScoped<IDocumentRepository, DocumentRepository>();
        services.AddScoped<IHybridSearchRepository, HybridSearchRepository>();
        services.AddScoped<IRagQueryLogRepository, RagQueryLogRepository>();
        services.AddSingleton<IDocumentParser, PdfPigDocumentParser>();
        services.AddSingleton<IDocumentParser, MarkdownDocumentParser>();

        // 6. Application Core Services & Bounded Channel Queue
        services.AddSingleton<IDocumentIngestionQueue>(_ => new ChannelDocumentIngestionQueue());
        services.AddSingleton<DocumentUploadValidator>();
        services.AddSingleton<ITextChunker>(sp =>
            new RecursiveTextChunker(sp.GetRequiredService<IOptions<ChunkingOptions>>().Value));
        services.AddScoped<DocumentIngestionService>();
        services.AddScoped(sp => new HybridSearchService(
            sp.GetRequiredService<IEmbeddingGenerator<string, Embedding<float>>>(),
            sp.GetRequiredService<IHybridSearchRepository>(),
            sp.GetRequiredService<IAiModelInfo>(),
            sp.GetRequiredService<IOptions<RetrievalOptions>>().Value));
        services.AddScoped<IQueryRewriter, ConversationalQueryRewriter>();
        services.AddScoped(sp => new NeighborChunkExpander(
            sp.GetRequiredService<IHybridSearchRepository>(),
            sp.GetRequiredService<IOptions<RetrievalOptions>>().Value));
        services.AddScoped(sp => new RagOrchestratorService(
            sp.GetRequiredService<IEmbeddingGenerator<string, Embedding<float>>>(),
            sp.GetRequiredService<ISemanticCacheService>(),
            sp.GetRequiredService<HybridSearchService>(),
            sp.GetRequiredService<IChatClient>(),
            sp.GetRequiredService<IAiModelInfo>(),
            sp.GetRequiredService<IOptions<RetrievalOptions>>().Value,
            sp.GetRequiredService<IRagQueryLogRepository>(),
            sp.GetRequiredService<IQueryRewriter>(),
            sp.GetRequiredService<NeighborChunkExpander>()));

        return services;
    }

    private static void RegisterDapperTypeHandlersOnce()
    {
        if (Interlocked.Exchange(ref _dapperTypeHandlersRegistered, 1) == 0)
        {
            SqlMapper.AddTypeHandler(new VectorTypeHandler());
        }
    }

    private sealed class OptionsAiModelInfo(IOptions<AiOptions> options) : IAiModelInfo
    {
        public string Provider => options.Value.Provider;
        public string ChatModel => options.Value.ChatModel;
        public string EmbeddingModel => options.Value.EmbeddingModel;
        public int VectorDimensions => options.Value.VectorDimensions;
    }
}