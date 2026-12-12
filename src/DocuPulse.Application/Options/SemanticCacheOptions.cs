using System.ComponentModel.DataAnnotations;

namespace DocuPulse.Application.Options;

public sealed class SemanticCacheOptions
{
    public const string SectionName = "SemanticCache";

    public bool Enabled { get; init; } = true;

    [Range(0.50, 0.999, ErrorMessage = "SemanticCache:SimilarityThreshold 0.50 ile 0.999 arasında olmalıdır.")]
    public double SimilarityThreshold { get; init; } = 0.94;

    [Range(1, 720, ErrorMessage = "SemanticCache:TtlHours 1 ile 720 saat arasında olmalıdır.")]
    public int TtlHours { get; init; } = 24;

    [Range(10, 2000, ErrorMessage = "SemanticCache:MaxEntriesPerScope 10 ile 2000 arasında olmalıdır.")]
    public int MaxEntriesPerScope { get; init; } = 200;
}