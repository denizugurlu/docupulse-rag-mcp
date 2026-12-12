using System.ComponentModel.DataAnnotations;

namespace DocuPulse.Application.Options;

public sealed class RetrievalOptions : IValidatableObject
{
    public const string SectionName = "Retrieval";

    [Range(5, 100, ErrorMessage = "Retrieval:CandidateLimit 5 ile 100 arasında olmalıdır.")]
    public int CandidateLimit { get; init; } = 20;

    [Range(1, 200, ErrorMessage = "Retrieval:RrfK 1 ile 200 arasında olmalıdır.")]
    public int RrfK { get; init; } = 60;

    [Range(1, 15, ErrorMessage = "Retrieval:DefaultTopK 1 ile 15 arasında olmalıdır.")]
    public int DefaultTopK { get; init; } = 5;

    [Range(1, 30, ErrorMessage = "Retrieval:MaxTopK 1 ile 30 arasında olmalıdır.")]
    public int MaxTopK { get; init; } = 15;

    [Range(0.0, 1.0, ErrorMessage = "Retrieval:MinCosineSimilarity 0.0 ile 1.0 arasında olmalıdır.")]
    public double MinCosineSimilarity { get; init; } = 0.35;

    [Range(0.0, 1.0, ErrorMessage = "Retrieval:MinRrfScore 0.0 ile 1.0 arasında olmalıdır.")]
    public double MinRrfScore { get; init; } = 0.005;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (DefaultTopK > MaxTopK)
        {
            yield return new ValidationResult(
                $"Retrieval:DefaultTopK ({DefaultTopK}), Retrieval:MaxTopK ({MaxTopK}) değerinden büyük olamaz.",
                [nameof(DefaultTopK), nameof(MaxTopK)]);
        }

        if (MaxTopK > CandidateLimit)
        {
            yield return new ValidationResult(
                $"Retrieval:MaxTopK ({MaxTopK}), Retrieval:CandidateLimit ({CandidateLimit}) değerinden büyük olamaz.",
                [nameof(MaxTopK), nameof(CandidateLimit)]);
        }
    }
}