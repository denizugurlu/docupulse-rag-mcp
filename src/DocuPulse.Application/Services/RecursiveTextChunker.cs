using System.Text;
using DocuPulse.Application.Abstractions;
using DocuPulse.Application.Options;
using DocuPulse.Domain.Common;

namespace DocuPulse.Application.Services;

public sealed class RecursiveTextChunker : ITextChunker
{
    // En büyük anlamsal sınırdan en küçüğe doğru bölme önceliği
    private static readonly string[] Separators =
    [
        "\n\n",
        "\n",
        ". ",
        "! ",
        "? ",
        "; ",
        ", ",
        " "
    ];

    private readonly ChunkingOptions _defaultOptions;

    public RecursiveTextChunker(ChunkingOptions? defaultOptions = null)
    {
        _defaultOptions = defaultOptions ?? new ChunkingOptions();
    }

    public Result<IReadOnlyList<TextChunkDraft>> Chunk(
        ParsedDocument document,
        ChunkingOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(document);

        ChunkingOptions cfg = options ?? _defaultOptions;
        if (cfg.ChunkSize <= 0)
        {
            return Error.Validation("Chunking.InvalidChunkSize", "ChunkSize pozitif olmalıdır.");
        }

        if (cfg.Overlap < 0 || cfg.Overlap >= cfg.ChunkSize)
        {
            return Error.Validation("Chunking.InvalidOverlap", "Overlap 0 ile ChunkSize arasında olmalıdır.");
        }

        if (cfg.MaxChunksPerDocument <= 0)
        {
            return Error.Validation("Chunking.InvalidMaxChunks", "MaxChunksPerDocument pozitif olmalıdır.");
        }

        var drafts = new List<TextChunkDraft>();
        int nextChunkIndex = 0;

        foreach (ParsedSection section in document.Sections)
        {
            string normalized = NormalizeWhitespace(section.Text);
            if (string.IsNullOrEmpty(normalized))
            {
                continue;
            }

            List<string> sectionChunks = SplitSectionWithOverlap(normalized, cfg.ChunkSize, cfg.Overlap);

            foreach (string chunkText in sectionChunks)
            {
                if (drafts.Count >= cfg.MaxChunksPerDocument)
                {
                    return Error.Validation(
                        "Chunking.MaxChunksExceeded",
                        $"Doküman parça sayısı izin verilen maksimum sınırı ({cfg.MaxChunksPerDocument}) aştı.");
                }

                drafts.Add(new TextChunkDraft(
                    ChunkIndex: nextChunkIndex++,
                    PageNumber: section.PageNumber,
                    SectionTitle: section.SectionTitle,
                    Content: chunkText,
                    TokenEstimate: EstimateTokens(chunkText)));
            }
        }

        if (drafts.Count == 0)
        {
            return Error.Validation(
                "Chunking.EmptyContent",
                "Dokümandan okunabilir metin çıkarılamadı (taranmış görsel PDF veya boş dosya olabilir).");
        }

        return drafts;
    }

    private static List<string> SplitSectionWithOverlap(string text, int chunkSize, int overlap)
    {
        // Bölüm zaten tek parçaya sığıyorsa hiç bölme
        if (text.Length <= chunkSize)
        {
            return [text];
        }

        // Overlap eklendiğinde toplam uzunluğun chunkSize'ı aşmaması için ham parça bütçesi
        int effectiveBudget = Math.Max(1, chunkSize - (overlap > 0 ? overlap + 1 : 0));
        List<string> rawPieces = SplitRecursive(text, effectiveBudget, separatorIndex: 0);

        if (overlap == 0 || rawPieces.Count <= 1)
        {
            return rawPieces;
        }

        var result = new List<string>(rawPieces.Count) { rawPieces[0] };

        for (int i = 1; i < rawPieces.Count; i++)
        {
            string overlapPrefix = ExtractOverlapTail(rawPieces[i - 1], overlap);
            string combined = string.IsNullOrEmpty(overlapPrefix)
                ? rawPieces[i]
                : $"{overlapPrefix} {rawPieces[i]}";

            result.Add(combined);
        }

        return result;
    }

    private static List<string> SplitRecursive(string text, int maxLength, int separatorIndex)
    {
        string trimmed = text.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return [];
        }

        if (trimmed.Length <= maxLength)
        {
            return [trimmed];
        }

        // Tüm ayırıcılar tükendiyse (ör. boşluksuz çok uzun tek bir kod/token) zorunlu karakter kesimi yap
        if (separatorIndex >= Separators.Length)
        {
            return HardSlice(trimmed, maxLength);
        }

        string separator = Separators[separatorIndex];
        string[] rawParts = trimmed.Split(separator, StringSplitOptions.RemoveEmptyEntries);

        // Bu ayırıcı metinde hiç geçmiyorsa bir alt (daha ince) ayırıcıya geç
        if (rawParts.Length <= 1)
        {
            return SplitRecursive(trimmed, maxLength, separatorIndex + 1);
        }

        string punctuation = separator.Trim();
        string joiner = separator.Contains('\n') ? separator : " ";

        var normalizedParts = new List<string>(rawParts.Length);
        for (int i = 0; i < rawParts.Length; i++)
        {
            string part = rawParts[i].Trim();
            if (string.IsNullOrEmpty(part))
            {
                continue;
            }

            // Cümle sonu noktalama işaretini (. ! ? ; ,) bölünen parçanın sonuna geri ekle
            if (i < rawParts.Length - 1 &&
                !string.IsNullOrEmpty(punctuation) &&
                !part.EndsWith(punctuation, StringComparison.Ordinal))
            {
                part += punctuation;
            }

            normalizedParts.Add(part);
        }

        var output = new List<string>();
        var buffer = new StringBuilder();

        foreach (string part in normalizedParts)
        {
            // Tek bir parça bile maxLength'tan büyükse önce tamponu boşalt, sonra parçayı daha ince böl
            if (part.Length > maxLength)
            {
                FlushBuffer(buffer, output);
                output.AddRange(SplitRecursive(part, maxLength, separatorIndex + 1));
                continue;
            }

            int candidateLength = buffer.Length == 0
                ? part.Length
                : buffer.Length + joiner.Length + part.Length;

            if (candidateLength <= maxLength)
            {
                if (buffer.Length > 0)
                {
                    buffer.Append(joiner);
                }

                buffer.Append(part);
            }
            else
            {
                FlushBuffer(buffer, output);
                buffer.Append(part);
            }
        }

        FlushBuffer(buffer, output);
        return output;
    }

    private static List<string> HardSlice(string text, int maxLength)
    {
        var slices = new List<string>();
        for (int pos = 0; pos < text.Length; pos += maxLength)
        {
            int len = Math.Min(maxLength, text.Length - pos);
            slices.Add(text.Substring(pos, len));
        }

        return slices;
    }

    private static string ExtractOverlapTail(string previousPiece, int overlap)
    {
        if (overlap <= 0 || string.IsNullOrEmpty(previousPiece))
        {
            return string.Empty;
        }

        if (previousPiece.Length <= overlap)
        {
            return previousPiece;
        }

        int start = previousPiece.Length - overlap;
        string tail = previousPiece[start..];

        // Kesim noktası kelimenin ortasına denk geldiyse bir sonraki tam kelime başından al
        if (start > 0 && !char.IsWhiteSpace(previousPiece[start - 1]))
        {
            int firstSpace = tail.IndexOfAny([' ', '\n', '\t']);
            if (firstSpace >= 0 && firstSpace + 1 < tail.Length)
            {
                return tail[(firstSpace + 1)..].Trim();
            }
        }

        return tail.Trim();
    }

    private static void FlushBuffer(StringBuilder buffer, List<string> output)
    {
        if (buffer.Length > 0)
        {
            output.Add(buffer.ToString().Trim());
            buffer.Clear();
        }
    }

    private static string NormalizeWhitespace(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        return text
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Trim();
    }

    private static int EstimateTokens(string content) =>
        Math.Max(1, (int)Math.Ceiling(content.Length / 4.0));
}