using System.Security.Cryptography;
using DocuPulse.Domain.Common;

namespace DocuPulse.Domain.ValueObjects;

public sealed record ContentHash
{
    public const int ExpectedLength = 64;

    private ContentHash(string value)
    {
        Value = value;
    }

    public string Value { get; }

    public static ContentHash FromBytes(ReadOnlySpan<byte> data)
    {
        byte[] hashBytes = SHA256.HashData(data);
        string hex = Convert.ToHexStringLower(hashBytes);
        return new ContentHash(hex);
    }

    public static Result<ContentHash> Create(string? rawHash)
    {
        if (string.IsNullOrWhiteSpace(rawHash))
        {
            return Error.Validation("ContentHash.Empty", "İçerik SHA-256 özeti boş olamaz.");
        }

        string trimmed = rawHash.Trim();

        if (trimmed.Length != ExpectedLength)
        {
            return Error.Validation(
                "ContentHash.InvalidLength",
                $"SHA-256 özeti tam {ExpectedLength} karakter olmalıdır.");
        }

        foreach (char c in trimmed)
        {
            if (!char.IsAsciiHexDigit(c))
            {
                return Error.Validation(
                    "ContentHash.InvalidFormat",
                    "SHA-256 özeti yalnızca onaltılık (0-9, a-f) karakterler içerebilir.");
            }
        }

        return new ContentHash(trimmed.ToLowerInvariant());
    }

    public override string ToString() => Value;
}