using System.Diagnostics;
using System.Text.Encodings.Web;
using System.Text.Json;
using DocuPulse.Api.Security;
using DocuPulse.Application.Contracts;
using DocuPulse.Application.Services;

namespace DocuPulse.Api.Endpoints;

public static class ChatStreamEndpoints
{
    private static readonly JsonSerializerOptions SseJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static IEndpointRouteBuilder MapChatStreamEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/chat/stream", StreamChatAsync)
            .WithTags("Chat")
            .RequireRateLimiting(RateLimitingExtensions.QueryPolicyName);

        return app;
    }

    private static async Task StreamChatAsync(
        RagChatRequest request,
        RagOrchestratorService ragOrchestrator,
        HttpContext httpContext,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        ILogger logger = loggerFactory.CreateLogger("DocuPulse.Api.ChatStream");

        httpContext.Response.Headers.ContentType = "text/event-stream; charset=utf-8";
        httpContext.Response.Headers.CacheControl = "no-cache";
        httpContext.Response.Headers["X-Accel-Buffering"] = "no";

        string? traceId = Activity.Current?.TraceId.ToString();
        if (!string.IsNullOrEmpty(traceId))
        {
            httpContext.Response.Headers["X-Trace-Id"] = traceId;
        }

        try
        {
            await foreach (RagStreamEvent streamEvent in ragOrchestrator.StreamAnswerAsync(
                request,
                onCacheEvaluated: isHit => httpContext.Response.Headers["X-Cache"] = isHit ? "HIT" : "MISS",
                cancellationToken: cancellationToken))
            {
                await WriteSseEventAsync(httpContext.Response, streamEvent, cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            logger.LogInformation("İstemci SSE bağlantısını sonlandırdı.");
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "SSE RAG akışı sırasında beklenmeyen hata oluştu.");

            if (!cancellationToken.IsCancellationRequested)
            {
                await WriteSseEventAsync(
                    httpContext.Response,
                    RagStreamEvent.FromError("Rag.UnexpectedError", "Yanıt üretilirken beklenmeyen bir hata oluştu."),
                    CancellationToken.None);
            }
        }
    }

    private static async Task WriteSseEventAsync(
        HttpResponse response,
        RagStreamEvent streamEvent,
        CancellationToken cancellationToken)
    {
        (string eventName, object payload) = streamEvent.EventType switch
        {
            RagStreamEventType.Token => ("token", (object)new { text = streamEvent.Text }),
            RagStreamEventType.Citations => ("citations", (object)(streamEvent.Citations ?? [])),
            RagStreamEventType.Done => ("done", (object)streamEvent.Done!),
            RagStreamEventType.Error => ("error", (object)new
            {
                code = streamEvent.ErrorCode,
                message = streamEvent.ErrorMessage
            }),
            _ => ("error", (object)new { code = "Rag.UnknownEvent", message = "Bilinmeyen akış olayı." })
        };

        string json = JsonSerializer.Serialize(payload, SseJsonOptions);
        await response.WriteAsync($"event: {eventName}\ndata: {json}\n\n", cancellationToken);
        await response.Body.FlushAsync(cancellationToken);
    }
}