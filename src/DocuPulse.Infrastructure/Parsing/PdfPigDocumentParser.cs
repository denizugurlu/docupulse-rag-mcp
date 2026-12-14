using DocuPulse.Application.Abstractions;
using DocuPulse.Domain.Common;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace DocuPulse.Infrastructure.Parsing;

public sealed class PdfPigDocumentParser : IDocumentParser
{
    public string SupportedContentType => "application/pdf";

    public Result<ParsedDocument> Parse(ReadOnlyMemory<byte> content)
    {
        if (content.IsEmpty)
        {
            return Error.Validation("Parser.EmptyPdf", "PDF içeriği boş olamaz.");
        }

        try
        {
            // Diske hiç yazmadan yalnızca bellek içi akıştan oku
            using var stream = new MemoryStream(content.ToArray(), writable: false);
            using PdfDocument pdf = PdfDocument.Open(stream);

            if (pdf.NumberOfPages <= 0)
            {
                return Error.Validation("Parser.NoPages", "PDF dosyası geçerli sayfa içermiyor.");
            }

            var sections = new List<ParsedSection>(pdf.NumberOfPages);

            foreach (Page page in pdf.GetPages())
            {
                // ContentOrderTextExtractor kelime boşluklarını ve okuma sırasını ham page.Text'ten daha iyi korur;
                // PostgreSQL UTF-8 TEXT sütunlarını bozan NUL (\0) karakterlerini temizle
                string pageText = ContentOrderTextExtractor.GetText(page).Replace("\0", string.Empty);
                if (string.IsNullOrWhiteSpace(pageText))
                {
                    continue;
                }

                sections.Add(new ParsedSection(
                    Text: pageText.Trim(),
                    PageNumber: page.Number,
                    SectionTitle: null));
            }

            return new ParsedDocument(pdf.NumberOfPages, sections);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return Error.Validation(
                "Parser.InvalidPdf",
                $"PDF dosyası okunamadı (bozuk veya şifreli olabilir): {ex.Message}");
        }
    }
}