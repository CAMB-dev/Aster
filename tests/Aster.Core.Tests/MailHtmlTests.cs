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
    public void Policy_goes_inside_an_existing_head_so_the_doctype_stays_first()
    {
        var doc = MailHtml.ToDocument(new MailBody("<!DOCTYPE html><html><head lang=\"en\"><title>t</title></head></html>", true), false);

        Assert.StartsWith("<!DOCTYPE html><html><head lang=\"en\"><meta http-equiv=\"Content-Security-Policy\"", doc);
    }

    [Fact]
    public void Plain_text_is_encoded_and_keeps_its_line_breaks()
    {
        var doc = MailHtml.ToDocument(new MailBody("a <b>\nc", false), false);

        Assert.EndsWith("<pre style=\"white-space:pre-wrap;font:inherit;margin:0\">a &lt;b&gt;\nc</pre>", doc);
    }
}
