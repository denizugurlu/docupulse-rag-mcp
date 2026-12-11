using System.Net;

namespace DocuPulse.Infrastructure.AI;

internal static class AiRetryPolicy
{
    public static bool IsTransient(Exception exception, CancellationToken cancellationToken)
    {
        // İstemci bağlantıyı kendisi iptal ettiyse (ör. SSE kapandıysa) asla tekrar deneme
        if (cancellationToken.IsCancellationRequested)
        {
            return false;
        }

        Exception? current = exception;
        while (current is not null)
        {
            if (current is HttpRequestException httpEx)
            {
                // StatusCode null ise DNS/soket kopması gibi geçici ağ hatasıdır
                if (httpEx.StatusCode is null || IsTransientStatusCode(httpEx.StatusCode.Value))
                {
                    return true;
                }

                // 400, 401, 403, 404 gibi kesin HTTP hatalarında tekrar deneme
                return false;
            }

            if (current is TimeoutException)
            {
                return true;
            }

            // Google.GenAI (ClientError/ServerError) veya OllamaSharp özel hataları içindeki geçici durumlar
            if (HasTransientProviderSignal(current))
            {
                return true;
            }

            current = current.InnerException;
        }

        return false;
    }

    public static TimeSpan CalculateDelay(int attemptNumber, int baseDelayMs)
    {
        // attemptNumber = 1 -> 1x, 2 -> 2x, 3 -> 4x (Exponential Backoff)
        int exponentialMs = baseDelayMs * (1 << (attemptNumber - 1));

        // 0 ile taban sürenin 1/3'ü arasında rastgele Jitter ekle (Thundering Herd koruması)
        int maxJitterMs = Math.Max(1, baseDelayMs / 3);
        int jitterMs = Random.Shared.Next(0, maxJitterMs);

        return TimeSpan.FromMilliseconds(exponentialMs + jitterMs);
    }

    private static bool IsTransientStatusCode(HttpStatusCode statusCode) =>
        statusCode is
            HttpStatusCode.RequestTimeout or      // 408
            HttpStatusCode.TooManyRequests or     // 429
            HttpStatusCode.InternalServerError or // 500
            HttpStatusCode.BadGateway or          // 502
            HttpStatusCode.ServiceUnavailable or  // 503
            HttpStatusCode.GatewayTimeout;        // 504

    private static bool HasTransientProviderSignal(Exception exception)
    {
        string typeName = exception.GetType().Name;
        bool isProviderException =
            typeName.Contains("ClientError", StringComparison.OrdinalIgnoreCase) ||
            typeName.Contains("ServerError", StringComparison.OrdinalIgnoreCase) ||
            typeName.Contains("ClientException", StringComparison.OrdinalIgnoreCase) ||
            typeName.Contains("ServerException", StringComparison.OrdinalIgnoreCase) ||
            typeName.Contains("ApiException", StringComparison.OrdinalIgnoreCase);

        if (!isProviderException || string.IsNullOrWhiteSpace(exception.Message))
        {
            return false;
        }

        return exception.Message.Contains("429", StringComparison.OrdinalIgnoreCase) ||
               exception.Message.Contains("503", StringComparison.OrdinalIgnoreCase) ||
               exception.Message.Contains("RESOURCE_EXHAUSTED", StringComparison.OrdinalIgnoreCase) ||
               exception.Message.Contains("UNAVAILABLE", StringComparison.OrdinalIgnoreCase) ||
               exception.Message.Contains("Too Many Requests", StringComparison.OrdinalIgnoreCase) ||
               exception.Message.Contains("Service Unavailable", StringComparison.OrdinalIgnoreCase);
    }
}