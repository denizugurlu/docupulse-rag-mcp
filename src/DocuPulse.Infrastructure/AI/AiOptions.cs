using System.ComponentModel.DataAnnotations;
using DocuPulse.Domain.Entities;

namespace DocuPulse.Infrastructure.AI;

public sealed class AiOptions : IValidatableObject
{
    public const string SectionName = "AI";

    public const string GeminiProvider = "Gemini";
    public const string OllamaProvider = "Ollama";

    [Required(ErrorMessage = "AI:Provider ayarı zorunludur ('Gemini' veya 'Ollama').")]
    public string Provider { get; init; } = GeminiProvider;

    public string? GeminiApiKey { get; init; }

    [Required(ErrorMessage = "AI:ChatModel ayarı zorunludur.")]
    public string ChatModel { get; init; } = "gemini-3.5-flash-lite";

    [Required(ErrorMessage = "AI:EmbeddingModel ayarı zorunludur.")]
    public string EmbeddingModel { get; init; } = "gemini-embedding-001";

    public int VectorDimensions { get; init; } = DocumentChunk.ExpectedVectorDimensions;

    public string OllamaEndpoint { get; init; } = "http://localhost:11434";

    [Range(1, 5, ErrorMessage = "AI:MaxRetryAttempts 1 ile 5 arasında olmalıdır.")]
    public int MaxRetryAttempts { get; init; } = 3;

    [Range(100, 10_000, ErrorMessage = "AI:BaseRetryDelayMs 100 ile 10000 ms arasında olmalıdır.")]
    public int BaseRetryDelayMs { get; init; } = 1000;

    public bool IsGemini => string.Equals(Provider, GeminiProvider, StringComparison.OrdinalIgnoreCase);
    public bool IsOllama => string.Equals(Provider, OllamaProvider, StringComparison.OrdinalIgnoreCase);

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!IsGemini && !IsOllama)
        {
            yield return new ValidationResult(
                $"Desteklenmeyen AI:Provider değeri: '{Provider}'. Yalnızca '{GeminiProvider}' veya '{OllamaProvider}' kullanılabilir.",
                [nameof(Provider)]);
        }

        if (VectorDimensions != DocumentChunk.ExpectedVectorDimensions)
        {
            yield return new ValidationResult(
                $"AI:VectorDimensions PostgreSQL vector({DocumentChunk.ExpectedVectorDimensions}) şemasıyla eşleşmelidir (gelen: {VectorDimensions}).",
                [nameof(VectorDimensions)]);
        }

        if (IsGemini)
        {
            bool missingOrPlaceholder =
                string.IsNullOrWhiteSpace(GeminiApiKey) ||
                string.Equals(GeminiApiKey.Trim(), "your_gemini_api_key_here", StringComparison.OrdinalIgnoreCase);

            if (missingOrPlaceholder)
            {
                yield return new ValidationResult(
                    "AI:Provider 'Gemini' seçiliyken geçerli bir AI:GeminiApiKey (.env içinde AI__GeminiApiKey) tanımlanmalıdır.",
                    [nameof(GeminiApiKey)]);
            }
        }

        if (IsOllama)
        {
            bool validUri = Uri.TryCreate(OllamaEndpoint, UriKind.Absolute, out Uri? uri)
                && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

            if (!validUri)
            {
                yield return new ValidationResult(
                    $"AI:Provider 'Ollama' seçiliyken AI:OllamaEndpoint geçerli bir HTTP/HTTPS adresi olmalıdır (gelen: '{OllamaEndpoint}').",
                    [nameof(OllamaEndpoint)]);
            }
        }
    }
}