using System.Threading.RateLimiting;

namespace DocuPulse.Api.Security;

public static class RateLimitingExtensions
{
    public const string QueryPolicyName = "query-sliding";
    public const string WritePolicyName = "write-sliding";

    public static IServiceCollection AddDocuPulseRateLimiting(this IServiceCollection services)
    {
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            options.OnRejected = async (context, cancellationToken) =>
            {
                context.HttpContext.Response.ContentType = "application/problem+json; charset=utf-8";
                await context.HttpContext.Response.WriteAsJsonAsync(new
                {
                    title = "RateLimit.Exceeded",
                    status = StatusCodes.Status429TooManyRequests,
                    detail = "Çok fazla istek gönderdiniz. Lütfen kısa bir süre bekleyip tekrar deneyin."
                }, cancellationToken);
            };

            // Arama ve RAG sohbet uçları: IP başına dakikada 20 istek (4 kayan dilim)
            options.AddPolicy(QueryPolicyName, httpContext =>
                RateLimitPartition.GetSlidingWindowLimiter(
                    partitionKey: GetClientKey(httpContext),
                    factory: _ => new SlidingWindowRateLimiterOptions
                    {
                        PermitLimit = 20,
                        Window = TimeSpan.FromMinutes(1),
                        SegmentsPerWindow = 4,
                        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                        QueueLimit = 0
                    }));

            // Doküman yükleme/silme uçları: IP başına dakikada 10 istek (2 kayan dilim)
            options.AddPolicy(WritePolicyName, httpContext =>
                RateLimitPartition.GetSlidingWindowLimiter(
                    partitionKey: GetClientKey(httpContext),
                    factory: _ => new SlidingWindowRateLimiterOptions
                    {
                        PermitLimit = 10,
                        Window = TimeSpan.FromMinutes(1),
                        SegmentsPerWindow = 2,
                        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                        QueueLimit = 0
                    }));
        });

        return services;
    }

    private static string GetClientKey(HttpContext context) =>
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
}