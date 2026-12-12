using System.ComponentModel.DataAnnotations;

namespace DocuPulse.Application.Options;

public sealed class ChunkingOptions : IValidatableObject
{
    public const string SectionName = "Chunking";

    [Range(100, 8000, ErrorMessage = "Chunking:ChunkSize 100 ile 8000 karakter arasında olmalıdır.")]
    public int ChunkSize { get; init; } = 1000;

    [Range(0, 2000, ErrorMessage = "Chunking:Overlap 0 ile 2000 karakter arasında olmalıdır.")]
    public int Overlap { get; init; } = 150;

    [Range(1, 2000, ErrorMessage = "Chunking:MaxChunksPerDocument 1 ile 2000 arasında olmalıdır.")]
    public int MaxChunksPerDocument { get; init; } = 500;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Overlap >= ChunkSize)
        {
            yield return new ValidationResult(
                $"Chunking:Overlap ({Overlap}), Chunking:ChunkSize ({ChunkSize}) değerinden küçük olmalıdır.",
                [nameof(Overlap), nameof(ChunkSize)]);
        }
    }
}