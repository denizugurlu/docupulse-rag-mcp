using DocuPulse.Domain.Common;

namespace DocuPulse.Domain.ValueObjects;

public sealed record DocumentTag
{
    public const int MaxLength = 64;

    private DocumentTag(string value)
    {
        Value = value;
    }

    public string Value { get; }

    public static Result<DocumentTag> Create(string? rawTag)
    {
        if (string.IsNullOrWhiteSpace(rawTag))
        {
            return Error.Validation("DocumentTag.Empty", "Doküman etiketi boş olamaz.");
        }

        string normalized = rawTag.Trim().ToLowerInvariant();

        if (normalized.Length > MaxLength)
        {
            return Error.Validation(
                "DocumentTag.TooLong",
                $"Doküman etiketi en fazla {MaxLength} karakter olabilir.");
        }

        foreach (char c in normalized)
        {
            bool isAllowed = char.IsLetterOrDigit(c) || c is '-' or '_' or '.';
            if (!isAllowed)
            {
                return Error.Validation(
                    "DocumentTag.InvalidCharacters",
                    "Doküman etiketi yalnızca harf, rakam, '-', '_' ve '.' karakterlerini içerebilir.");
            }
        }

        return new DocumentTag(normalized);
    }

    public override string ToString() => Value;
}