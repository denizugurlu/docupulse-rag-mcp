using System.ComponentModel.DataAnnotations;

namespace DocuPulse.Infrastructure.Persistence;

public sealed class DatabaseOptions
{
    public const string SectionName = "Database";

    [Required(ErrorMessage = "Database:ConnectionString (.env içinde Database__ConnectionString) zorunludur.")]
    public string ConnectionString { get; init; } = string.Empty;
}