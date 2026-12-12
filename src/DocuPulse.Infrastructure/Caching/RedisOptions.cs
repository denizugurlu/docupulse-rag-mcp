using System.ComponentModel.DataAnnotations;

namespace DocuPulse.Infrastructure.Caching;

public sealed class RedisOptions
{
    public const string SectionName = "Redis";

    [Required(ErrorMessage = "Redis:ConnectionString (.env içinde Redis__ConnectionString) zorunludur.")]
    public string ConnectionString { get; init; } = string.Empty;
}