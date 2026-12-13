using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace DocuPulse.Api.Security;

public sealed class SecurityOptions
{
    public const string SectionName = "Security";

    /// <summary>
    /// Doluysa POST/DELETE /api/documents uçları X-Api-Key başlığını zorunlu kılar.
    /// Boşsa geliştirme kolaylığı için pasif kalır.
    /// </summary>
    public string? WriteApiKey { get; init; }
}

public sealed class ApiKeyEndpointFilter(IOptions<SecurityOptions> securityOptions) : IEndpointFilter
{
    public const string HeaderName = "X-Api-Key";

    public async ValueTask<object?> InvokeAsync(
        EndpointFilterInvocationContext context,
        EndpointFilterDelegate next)
    {
        string? configuredKey = securityOptions.Value.WriteApiKey;

        // Opsiyonel koruma: .env içinde boş bırakıldıysa veya şablon değerdeyse kontrolü atla
        if (string.IsNullOrWhiteSpace(configuredKey) ||
            string.Equals(configuredKey.Trim(), "change_me_optional_write_api_key", StringComparison.OrdinalIgnoreCase))
        {
            return await next(context);
        }

        if (!context.HttpContext.Request.Headers.TryGetValue(HeaderName, out var providedValues) ||
            string.IsNullOrWhiteSpace(providedValues.ToString()))
        {
            return Results.Problem(
                title: "Auth.MissingApiKey",
                detail: $"Bu işlem için '{HeaderName}' başlığı zorunludur.",
                statusCode: StatusCodes.Status401Unauthorized);
        }

        // Timing attack koruması: her iki anahtarı 32 baytlık SHA-256'ya çevirip sabit zamanda kıyasla
        byte[] expectedHash = SHA256.HashData(Encoding.UTF8.GetBytes(configuredKey.Trim()));
        byte[] providedHash = SHA256.HashData(Encoding.UTF8.GetBytes(providedValues.ToString().Trim()));

        if (!CryptographicOperations.FixedTimeEquals(expectedHash, providedHash))
        {
            return Results.Problem(
                title: "Auth.InvalidApiKey",
                detail: "Geçersiz API anahtarı.",
                statusCode: StatusCodes.Status401Unauthorized);
        }

        return await next(context);
    }
}