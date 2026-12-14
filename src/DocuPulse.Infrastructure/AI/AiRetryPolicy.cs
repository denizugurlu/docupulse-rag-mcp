using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;

namespace DocuPulse.Infrastructure.AI;

internal static partial class AiRetryPolicy
{
    private const int MaxServerHintDelaySeconds = 65;

    [GeneratedRegex(@"retry\s+in\s+(?<sec>\d+(?:\.\d+)?)s", RegexOptions.IgnoreCase)]
    private static partial Regex RetryInSecondsRegex();

    [GeneratedRegex(@"""retryDelay""\s*:\s*""(?<sec>\d+(?:\.\d+)?)s""", RegexOptions.IgnoreCase)]
    private static partial Regex JsonRetryDelayRegex();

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

    public static TimeSpan CalculateDelay(int attemptNumber, int baseDelayMs, Exception? exception = null)
    {
        // attemptNumber = 1 -> 1x, 2 -> 2x, 3 -> 4x (Exponential Backoff)
        int exponentialMs = baseDelayMs * (1 << (attemptNumber - 1));

        // 0 ile taban sürenin 1/3'ü arasında rastgele Jitter ekle (Thundering Herd koruması)
        int maxJitterMs = Math.Max(1, baseDelayMs / 3);
        int jitterMs = Random.Shared.Next(0, maxJitterMs);

        TimeSpan backoffDelay = TimeSpan.FromMilliseconds(exponentialMs + jitterMs);

        // Sunucu açıkça bekleme süresi verdiyse (ör. Gemini "Please retry in 9.56s" / retryDelay:"9s"),
        // pencere sıfırlanana kadar en az o süre + 1 sn güvenlik payı bekle
        if (exception is not null && TryParseServerRetryDelay(exception, out TimeSpan serverHint))
        {
            TimeSpan bufferedHint = serverHint + TimeSpan.FromSeconds(1);
            return bufferedHint > backoffDelay ? bufferedHint : backoffDelay;
        }

        return backoffDelay;
    }

    internal static bool TryParseServerRetryDelay(Exception exception, out TimeSpan delay)
    {
        Exception? current = exception;
        while (current is not null)
        {
            string msg = current.Message;
            if (!string.IsNullOrWhiteSpace(msg))
            {
                Match match = RetryInSecondsRegex().Match(msg);
                if (!match.Success)
                {
                    match = JsonRetryDelayRegex().Match(msg);
                }

                if (match.Success &&
                    double.TryParse(match.Groups["sec"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds) &&
                    seconds > 0)
                {
                    double clamped = Math.Min(seconds, MaxServerHintDelaySeconds);
                    delay = TimeSpan.FromSeconds(clamped);
                    return true;
                }
            }

            current = current.InnerException;
        }

        delay = TimeSpan.Zero;
        return false;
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
               exception.Message.Contains("Service Unavailable", StringComparison.OrdinalIgnoreCase) ||
               exception.Message.Contains("Quota exceeded", StringComparison.OrdinalIgnoreCase) ||
               exception.Message.Contains("exceeded your current quota", StringComparison.OrdinalIgnoreCase) ||
               exception.Message.Contains("QuotaFailure", StringComparison.OrdinalIgnoreCase) ||
               exception.Message.Contains("retryDelay", StringComparison.OrdinalIgnoreCase);
    }
}