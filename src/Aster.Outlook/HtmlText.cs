using System.Net;
using System.Text.RegularExpressions;

namespace Aster.Outlook;

internal static partial class HtmlText
{
    /// <summary>Plain text to an HTML fragment that keeps its line breaks.</summary>
    public static string FromPlainText(string text) =>
        "<div>" + WebUtility.HtmlEncode(text.ReplaceLineEndings("\n")).Replace("\n", "<br>") + "</div>";

    /// <summary>Puts <paramref name="fragment"/> at the start of the document's body
    /// (or the start of the content if it has no body tag).</summary>
    public static string PrependToBody(string? document, string fragment)
    {
        if (string.IsNullOrEmpty(document)) return fragment;
        var body = BodyTag().Match(document);
        return body.Success
            ? document.Insert(body.Index + body.Length, fragment)
            : fragment + document;
    }

    [GeneratedRegex(@"<body\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex BodyTag();
}
