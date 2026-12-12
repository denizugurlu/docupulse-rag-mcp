namespace DocuPulse.Application.Security;

public static class PromptContentSanitizer
{
    /// <summary>
    /// Doküman metnindeki XML etiket kırıcı karakterleri (&amp;, &lt;, &gt;) kaçışlar.
    /// Böylece belge içine gizlenmiş &lt;/chunk&gt; veya &lt;/retrieved_documents&gt; ifadeleri
    /// XML izolasyon bloğundan dışarı kaçamaz.
    /// </summary>
    public static string SanitizeContent(string? rawContent)
    {
        if (string.IsNullOrEmpty(rawContent))
        {
            return string.Empty;
        }

        return rawContent
            .Replace("\0", string.Empty, StringComparison.Ordinal)
            .Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal);
    }

    /// <summary>
    /// XML öznitelikleri (file="...", section="...") için tırnak ve satır sonlarını da temizler.
    /// </summary>
    public static string SanitizeAttribute(string? rawAttribute)
    {
        if (string.IsNullOrWhiteSpace(rawAttribute))
        {
            return string.Empty;
        }

        return SanitizeContent(rawAttribute)
            .Replace("\"", "&quot;", StringComparison.Ordinal)
            .Replace("\r", " ", StringComparison.Ordinal)
            .Replace("\n", " ", StringComparison.Ordinal)
            .Trim();
    }
}