using System.Text;
using DocuPulse.Application.Abstractions;
using DocuPulse.Domain.Common;

namespace DocuPulse.Infrastructure.Parsing;

public sealed class MarkdownDocumentParser : IDocumentParser
{
    public string SupportedContentType => "text/markdown";

    public Result<ParsedDocument> Parse(ReadOnlyMemory<byte> content)
    {
        if (content.IsEmpty)
        {
            return Error.Validation("Parser.EmptyMarkdown", "Markdown içeriği boş olamaz.");
        }

        string text = Encoding.UTF8.GetString(content.Span)
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n');

        string[] lines = text.Split('\n');
        var sections = new List<ParsedSection>();
        var headingStack = new Stack<(int Level, string Title)>();
        var buffer = new StringBuilder();

        bool inFencedCodeBlock = false;
        string? currentSectionTitle = null;

        foreach (string rawLine in lines)
        {
            string trimmedStart = rawLine.TrimStart();

            // ``` veya ~~~ ile açılan/kapanan kod bloklarını takip et (içindeki # yorumları başlık sayma!)
            if (trimmedStart.StartsWith("```", StringComparison.Ordinal) ||
                trimmedStart.StartsWith("~~~", StringComparison.Ordinal))
            {
                inFencedCodeBlock = !inFencedCodeBlock;
                buffer.AppendLine(rawLine);
                continue;
            }

            if (!inFencedCodeBlock && TryParseHeading(trimmedStart, out int level, out string title))
            {
                FlushSection(buffer, currentSectionTitle, sections);

                // Üst seviye yeni bir başlık geldiğinde alt başlıkları yığından çıkar
                while (headingStack.Count > 0 && headingStack.Peek().Level >= level)
                {
                    headingStack.Pop();
                }

                headingStack.Push((level, title));
                currentSectionTitle = BuildBreadcrumb(headingStack);
                continue;
            }

            buffer.AppendLine(rawLine);
        }

        FlushSection(buffer, currentSectionTitle, sections);

        return new ParsedDocument(PageCount: 1, Sections: sections);
    }

    private static bool TryParseHeading(string trimmedStart, out int level, out string title)
    {
        level = 0;
        title = string.Empty;

        int hashCount = 0;
        while (hashCount < trimmedStart.Length && trimmedStart[hashCount] == '#')
        {
            hashCount++;
        }

        // Geçerli Markdown başlığı: 1..6 arası '#' ve hemen ardından bir boşluk
        if (hashCount is < 1 or > 6 || hashCount >= trimmedStart.Length || trimmedStart[hashCount] != ' ')
        {
            return false;
        }

        string candidateTitle = trimmedStart[(hashCount + 1)..].Trim().TrimEnd('#').Trim();
        if (string.IsNullOrEmpty(candidateTitle))
        {
            return false;
        }

        level = hashCount;
        title = candidateTitle;
        return true;
    }

    private static string BuildBreadcrumb(Stack<(int Level, string Title)> headingStack) =>
        string.Join(" > ", headingStack.Reverse().Select(item => item.Title));

    private static void FlushSection(
        StringBuilder buffer,
        string? sectionTitle,
        List<ParsedSection> sections)
    {
        string body = buffer.ToString().Trim();
        buffer.Clear();

        if (string.IsNullOrEmpty(body))
        {
            return;
        }

        sections.Add(new ParsedSection(
            Text: body,
            PageNumber: null,
            SectionTitle: sectionTitle));
    }
}