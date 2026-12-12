using System.Text;
using DocuPulse.Application.Security;
using DocuPulse.Domain.Common;
using DocuPulse.Domain.Entities;

namespace DocuPulse.UnitTests.Security;

public sealed class DocumentUploadValidatorTests
{
    private readonly DocumentUploadValidator _sut = new();

    [Fact]
    public void Validate_ReturnsSuccess_ForValidPdfMagicBytes()
    {
        byte[] fakePdfHeader = "%PDF-1.7\n%DocuPulse test content"u8.ToArray();

        Result<ValidatedDocumentFile> result = _sut.Validate("../../gizli/rapor.pdf", fakePdfHeader);

        Assert.True(result.IsSuccess);
        // Path traversal temizlenmiş olmalı: yalnızca dosya adı kalmalı
        Assert.Equal("rapor.pdf", result.Value.SafeFileName);
        Assert.Equal("application/pdf", result.Value.ContentType);
    }

    [Fact]
    public void Validate_RejectsSpoofedPdf_WithoutMagicBytes()
    {
        // MZ header (Windows .exe) ama adı .pdf yapılmış!
        byte[] disguisedExe = "MZ\x90\x00This is not a PDF"u8.ToArray();

        Result<ValidatedDocumentFile> result = _sut.Validate("virus.pdf", disguisedExe);

        Assert.True(result.IsFailure);
        Assert.Equal("Upload.InvalidPdfSignature", result.Error.Code);
        Assert.Equal(ErrorType.Validation, result.Error.Type);
    }

    [Fact]
    public void Validate_ReturnsSuccess_ForValidTurkishUtf8Markdown()
    {
        byte[] markdownBytes = Encoding.UTF8.GetBytes("# Hata Kodları\n\n`ERR-4092` geçici kota aşımıdır.");

        Result<ValidatedDocumentFile> result = _sut.Validate("api_error_codes.md", markdownBytes);

        Assert.True(result.IsSuccess);
        Assert.Equal("api_error_codes.md", result.Value.SafeFileName);
        Assert.Equal("text/markdown", result.Value.ContentType);
    }

    [Fact]
    public void Validate_RejectsBinaryFileDisguisedAsMarkdown()
    {
        byte[] binaryBytes = [0x48, 0x65, 0x00, 0x6C, 0x6F]; // içinde 0x00 null byte var

        Result<ValidatedDocumentFile> result = _sut.Validate("sahte.md", binaryBytes);

        Assert.True(result.IsFailure);
        Assert.Equal("Upload.BinaryFileDisguisedAsMarkdown", result.Error.Code);
    }

    [Fact]
    public void Validate_RejectsFileExceeding10Mb_WithPayloadTooLarge()
    {
        byte[] oversized = new byte[Document.MaxFileSizeBytes + 1];
        "%PDF-"u8.CopyTo(oversized);

        Result<ValidatedDocumentFile> result = _sut.Validate("devasa.pdf", oversized);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.PayloadTooLarge, result.Error.Type);
    }

    [Theory]
    [InlineData("malware.exe")]
    [InlineData("document.docx")]
    [InlineData("script.js")]
    public void Validate_RejectsUnsupportedExtensions(string fileName)
    {
        byte[] bytes = "hello world"u8.ToArray();

        Result<ValidatedDocumentFile> result = _sut.Validate(fileName, bytes);

        Assert.True(result.IsFailure);
        Assert.Equal("Upload.UnsupportedExtension", result.Error.Code);
    }
}