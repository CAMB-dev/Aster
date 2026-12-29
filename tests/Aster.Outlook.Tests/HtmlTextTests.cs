namespace Aster.Outlook.Tests;

public class HtmlTextTests
{
    [Theory]
    [InlineData("a\r\nb", "<div>a<br>b</div>")]
    [InlineData("<b>&", "<div>&lt;b&gt;&amp;</div>")]
    public void Plain_text_is_encoded_and_keeps_line_breaks(string text, string expected) =>
        Assert.Equal(expected, HtmlText.FromPlainText(text));

    [Theory]
    [InlineData("<HTML><BODY dir=\"ltr\">q</BODY></HTML>", "<HTML><BODY dir=\"ltr\">NEWq</BODY></HTML>")]
    [InlineData("<p>q</p>", "NEW<p>q</p>")]
    [InlineData(null, "NEW")]
    public void Fragment_goes_at_the_start_of_the_body(string? doc, string expected) =>
        Assert.Equal(expected, HtmlText.PrependToBody(doc, "NEW"));
}
