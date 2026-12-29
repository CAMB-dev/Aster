using Aster.Core;

namespace Aster.Core.Tests;

public class MailHtmlTests
{
    [Theory]
    [InlineData("<img src=\"https://t.example.com/p.gif\">", true)]
    [InlineData("<img SRC='//cdn.example.com/a.png'>", true)]
    [InlineData("<td background=http://x.example.com/bg.jpg>", true)]
    [InlineData("<div style=\"background:url( 'https://x.example.com/a.png')\">", true)]
    [InlineData("<img src=\"data:image/png;base64,AAAA\"><img src=\"cid:logo\">", false)]
    [InlineData("<a href=\"https://example.com\">link</a>", false)]
    public void Detects_content_that_would_load_from_the_internet(string html, bool expected) =>
        Assert.Equal(expected, MailHtml.HasRemoteContent(new MailBody(html, IsHtml: true)));

    [Fact]
    public void Plain_text_never_counts_as_remote() =>
        Assert.False(MailHtml.HasRemoteContent(new MailBody("<img src=\"https://x\">", IsHtml: false)));

    [Fact]
    public void Blocks_scripts_and_remote_content_by_default()
    {
        var doc = MailHtml.ToDocument(new MailBody("<p>hi</p>", true), allowRemoteContent: false);

        Assert.StartsWith("<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; img-src data: cid:;", doc);
        Assert.DoesNotContain("https:", doc.Split("<p>")[0]);
        Assert.EndsWith("<p>hi</p>", doc);
    }

    [Fact]
    public void Allows_remote_images_and_styles_when_asked_but_still_no_scripts()
    {
        var doc = MailHtml.ToDocument(new MailBody("<p>hi</p>", true), allowRemoteContent: true);

        Assert.Contains("img-src data: cid: https: http:;", doc);
        Assert.Contains("default-src 'none'", doc);
        Assert.DoesNotContain("script-src", doc);
    }

    [Fact]
    public void Policy_comes_right_after_a_leading_doctype()
    {
        var doc = MailHtml.ToDocument(new MailBody("<!DOCTYPE html><html><head lang=\"en\"><title>t</title></head></html>", true), false);

        Assert.StartsWith("<!DOCTYPE html><meta http-equiv=\"Content-Security-Policy\"", doc);
    }

    [Fact]
    public void A_head_tag_hidden_in_a_comment_cannot_move_the_policy()
    {
        // If the policy were inserted after the first "<head>", it would land inside this comment and do nothing.
        var doc = MailHtml.ToDocument(new MailBody("<!-- <head> --><img src=\"https://t.example.com/p.gif\">", true), false);

        Assert.StartsWith("<meta http-equiv=\"Content-Security-Policy\"", doc);
        Assert.EndsWith("<!-- <head> --><img src=\"https://t.example.com/p.gif\">", doc);
    }

    [Theory]
    [InlineData("<meta http-equiv=\"refresh\" content=\"0;url=https://evil.example.com\">")]
    [InlineData("<META HTTP-EQUIV=Refresh CONTENT=\"0; URL=https://evil.example.com\">")]
    [InlineData("<meta content=\"0;url=https://evil.example.com\" http-equiv='refresh'>")]
    public void Meta_refresh_is_removed_so_a_message_cannot_navigate_by_itself(string tag)
    {
        var doc = MailHtml.ToDocument(new MailBody($"<html><head>{tag}</head><body>hi</body></html>", true), false);

        Assert.DoesNotContain("evil.example.com", doc);
        Assert.EndsWith("<html><head></head><body>hi</body></html>", doc);
    }

    [Fact]
    public void Plain_text_is_encoded_and_keeps_its_line_breaks()
    {
        var doc = MailHtml.ToDocument(new MailBody("a <b>\nc", false), false);

        Assert.EndsWith("<pre style=\"white-space:pre-wrap;font:inherit;margin:0\">a &lt;b&gt;\nc</pre>", doc);
    }
}
