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

        // The policy goes first, before anything the sender wrote, so no markup (such as a <head> inside
        // a comment) can move it somewhere it doesn't apply. Only a leading doctype stays in front.
        var html = MetaRefresh().Replace(body.Content, "");
        var doctype = LeadingDoctype().Match(html);
        return doctype.Success
            ? html.Insert(doctype.Length, head)
            : head + html;
    }

    [GeneratedRegex(@"^\s*<!DOCTYPE[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex LeadingDoctype();

    /// <summary>Meta refresh would let a message navigate the reader without a click.</summary>
    [GeneratedRegex(@"<meta\b[^>]*http-equiv\s*=\s*[""']?\s*refresh[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex MetaRefresh();

    [GeneratedRegex(@"\b(?:src|srcset|background)\s*=\s*[""']?\s*(?:https?:)?//|url\(\s*[""']?\s*(?:https?:)?//", RegexOptions.IgnoreCase)]
    private static partial Regex RemoteReference();
}
