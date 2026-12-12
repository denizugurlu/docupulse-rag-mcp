using DocuPulse.Domain.Common;

namespace DocuPulse.Application.Abstractions;

/// Dokümandan çıkarılan tek bir mantıksal bölüm (PDF'de bir sayfa, Markdown'da bir başlık bölümü).

public sealed record ParsedSection(
    string Text,
    int? PageNumber,
    string? SectionTitle);

public sealed record ParsedDocument(
    int PageCount,
    IReadOnlyList<ParsedSection> Sections);

public interface IDocumentParser
{
    string SupportedContentType { get; }

    Result<ParsedDocument> Parse(ReadOnlyMemory<byte> content);
}