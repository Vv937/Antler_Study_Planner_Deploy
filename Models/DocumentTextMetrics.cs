using System.Net;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;

namespace WebApplication1.Models;

public static partial class DocumentTextMetrics
{
    [GeneratedRegex(@"</?(?:p|div|h[1-6]|ul|ol|li|blockquote)\b[^>]*>|<br\s*/?>",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BlockTagPattern();

    [GeneratedRegex(@"<[^>]*>", RegexOptions.CultureInvariant)]
    private static partial Regex TagPattern();

    [GeneratedRegex(@"[ \t\f\v]+", RegexOptions.CultureInvariant)]
    private static partial Regex HorizontalWhitespacePattern();

    public static string ExtractPlainText(string? html)
    {
        if (string.IsNullOrEmpty(html)) return "";
        var withLineBreaks = BlockTagPattern().Replace(html, "\n");
        var withoutTags = TagPattern().Replace(withLineBreaks, "");
        var decoded = WebUtility.HtmlDecode(withoutTags).Replace("\r\n", "\n").Replace('\r', '\n');
        return string.Join("\n", decoded.Split('\n')
            .Select(line => HorizontalWhitespacePattern().Replace(line, " ").Trim())
            .Where(line => line.Length > 0));
    }

    public static int CountWords(string? html) =>
        WritingTextMetrics.CountWords(ExtractPlainText(html));

    public static string PlainTextToHtml(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "<p><br></p>";
        var paragraphs = text.Replace("\r\n", "\n").Replace('\r', '\n')
            .Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.Length > 0)
            .Select(line => $"<p>{HtmlEncoder.Default.Encode(line)}</p>")
            .ToArray();
        return paragraphs.Length == 0 ? "<p><br></p>" : string.Concat(paragraphs);
    }
}
