using System.Text;
using DocuPulse.Domain.Common;
using DocuPulse.Domain.Entities;

namespace DocuPulse.Application.Security;

public sealed record ValidatedDocumentFile(string SafeFileName, string ContentType);

public sealed class DocumentUploadValidator
{
    // Geçerli her PDF dosyasının ilk 5 baytı ASCII "%PDF-" olmalıdır
    private static readonly byte[] PdfMagicBytes = "%PDF-"u8.ToArray();

    // Geçersiz UTF-8 bayt dizisi görünce sessizce '?' koymak yerine hata fırlatan sıkı kod çözücü
    private static readonly UTF8Encoding StrictUtf8 = new(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: true);

    public Result<ValidatedDocumentFile> Validate(string? fileName, ReadOnlySpan<byte> content)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return Error.Validation("Upload.FileNameEmpty", "Dosya adı boş olamaz.");
        }

        string safeFileName = Path.GetFileName(fileName.Trim());
        if (string.IsNullOrWhiteSpace(safeFileName) || safeFileName.Length > Document.MaxFileNameLength)
        {
            return Error.Validation(
                "Upload.FileNameInvalid",
                $"Dosya adı geçerli olmalı ve en fazla {Document.MaxFileNameLength} karakter içermelidir.");
        }

        if (content.IsEmpty)
        {
            return Error.Validation("Upload.EmptyFile", "Yüklenen dosya boş olamaz.");
        }

        if (content.Length > Document.MaxFileSizeBytes)
        {
            return Error.PayloadTooLarge(
                "Upload.FileTooLarge",
                $"Dosya boyutu en fazla {Document.MaxFileSizeBytes / (1024 * 1024)} MB olabilir.");
        }

        string extension = Path.GetExtension(safeFileName).ToLowerInvariant();

        return extension switch
        {
            ".pdf" => ValidatePdf(safeFileName, content),
            ".md" => ValidateMarkdown(safeFileName, content),
            _ => Error.Validation(
                "Upload.UnsupportedExtension",
                $"Desteklenmeyen dosya uzantısı: '{extension}'. Yalnızca '.pdf' ve '.md' dosyaları kabul edilir.")
        };
    }

    private static Result<ValidatedDocumentFile> ValidatePdf(string safeFileName, ReadOnlySpan<byte> content)
    {
        if (content.Length < PdfMagicBytes.Length ||
            !content[..PdfMagicBytes.Length].SequenceEqual(PdfMagicBytes))
        {
            return Error.Validation(
                "Upload.InvalidPdfSignature",
                "Dosya uzantısı '.pdf' olsa da geçerli PDF imzası (%PDF-) taşımıyor.");
        }

        return new ValidatedDocumentFile(safeFileName, "application/pdf");
    }

    private static Result<ValidatedDocumentFile> ValidateMarkdown(string safeFileName, ReadOnlySpan<byte> content)
    {
        // İkili (binary) dosyalar neredeyse her zaman 0x00 (null byte) içerir
        if (content.IndexOf((byte)0) >= 0)
        {
            return Error.Validation(
                "Upload.BinaryFileDisguisedAsMarkdown",
                "Markdown dosyası ikili (null-byte) veri içeremez.");
        }

        try
        {
            string decoded = StrictUtf8.GetString(content);
            if (string.IsNullOrWhiteSpace(decoded))
            {
                return Error.Validation("Upload.EmptyMarkdown", "Markdown dosyası yalnızca boşluk içeremez.");
            }
        }
        catch (DecoderFallbackException)
        {
            return Error.Validation(
                "Upload.InvalidUtf8Markdown",
                "Markdown dosyası geçerli UTF-8 metin kodlamasına sahip olmalıdır.");
        }

        return new ValidatedDocumentFile(safeFileName, "text/markdown");
    }
}