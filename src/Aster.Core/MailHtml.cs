using System.Net;
using System.Text.RegularExpressions;

namespace Aster.Core;

/// <summary>Turns a message body into a page that is safe to show: no scripts, nothing loaded from the
/// network unless the user allows it (remote images are how senders track opens).</summary>
public static partial class MailHtml
{
    private const string BaseStyle =
        "<style>body{font-family:'Segoe UI',sans-serif;font-size:14px;margin:16px;overflow-wrap:anywhere}</style>";

    public static bool HasRemoteContent(MailBody body) => body.IsHtml && RemoteReference().IsMatch(body.Content);

    public static string ToDocument(MailBody body, bool allowRemoteContent)
    {
        var remote = allowRemoteContent ? " https: http:" : "";
        var head =
            $"<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; img-src data: cid:{remote}; " +
            $"style-src 'unsafe-inline'{remote}; font-src data:{remote}\">" +
            "<meta charset=\"utf-8\"><base target=\"_blank\">" + BaseStyle;

        if (!body.IsHtml)
            return head + "<pre style=\"white-space:pre-wrap;font:inherit;margin:0\">" + WebUtility.HtmlEncode(body.Content) + "</pre>";

        var headTag = HeadTag().Match(body.Content);
        return headTag.Success
            ? body.Content.Insert(headTag.Index + headTag.Length, head)
            : head + body.Content;
    }

    [GeneratedRegex(@"<head\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex HeadTag();

    [GeneratedRegex(@"\b(?:src|srcset|background)\s*=\s*[""']?\s*(?:https?:)?//|url\(\s*[""']?\s*(?:https?:)?//", RegexOptions.IgnoreCase)]
    private static partial Regex RemoteReference();
}
