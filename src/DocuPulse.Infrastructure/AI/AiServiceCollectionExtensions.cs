using Google.GenAI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OllamaSharp;

namespace DocuPulse.Infrastructure.AI;

public static class AiServiceCollectionExtensions
{
    public static IServiceCollection AddDocuPulseAi(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services
            .AddOptions<AiOptions>()
            .Bind(configuration.GetSection(AiOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        // Gemini kullanıldığında tek bir Client örneği hem Chat hem Embedding için paylaşılır
        services.AddSingleton(sp =>
        {
            AiOptions options = sp.GetRequiredService<IOptions<AiOptions>>().Value;
            return new Client(apiKey: options.GeminiApiKey);
        });

        // IChatClient: (Gemini veya Ollama) -> RetryingChatClient -> UseLogging
        services.AddSingleton<IChatClient>(sp =>
        {
            AiOptions options = sp.GetRequiredService<IOptions<AiOptions>>().Value;
            ILoggerFactory loggerFactory = sp.GetRequiredService<ILoggerFactory>();

            IChatClient innerClient = options.IsGemini
                ? sp.GetRequiredService<Client>().AsIChatClient(options.ChatModel)
                : new OllamaApiClient(new Uri(options.OllamaEndpoint), options.ChatModel);

            var retryingClient = new RetryingChatClient(
                innerClient,
                options.MaxRetryAttempts,
                options.BaseRetryDelayMs,
                loggerFactory.CreateLogger<RetryingChatClient>());

            return retryingClient
                .AsBuilder()
                .UseLogging(loggerFactory)
                .Build(sp);
        });

        // IEmbeddingGenerator: (Gemini 768-dim veya Ollama 768-dim) -> RetryingEmbeddingGenerator -> UseLogging
        services.AddSingleton<IEmbeddingGenerator<string, Embedding<float>>>(sp =>
        {
            AiOptions options = sp.GetRequiredService<IOptions<AiOptions>>().Value;
            ILoggerFactory loggerFactory = sp.GetRequiredService<ILoggerFactory>();

            IEmbeddingGenerator<string, Embedding<float>> innerGenerator = options.IsGemini
                ? sp.GetRequiredService<Client>().AsIEmbeddingGenerator(
                    defaultModelId: options.EmbeddingModel,
                    defaultModelDimensions: options.VectorDimensions)
                : new OllamaApiClient(new Uri(options.OllamaEndpoint), options.EmbeddingModel);

            var retryingGenerator = new RetryingEmbeddingGenerator(
                innerGenerator,
                options.MaxRetryAttempts,
                options.BaseRetryDelayMs,
                loggerFactory.CreateLogger<RetryingEmbeddingGenerator>());

            return retryingGenerator
                .AsBuilder()
                .UseLogging(loggerFactory)
                .Build(sp);
        });

        return services;
    }
}