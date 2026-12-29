using Aster.Core;

namespace Aster.Core.Tests;

public class ReaderNavigationPolicyTests
{
    [Theory]
    [InlineData("data:text/html;charset=utf-8;base64,PHA+aGk8L3A+")]
    [InlineData("about:blank")]
    public void Asters_own_content_loads(string uri) =>
        Assert.Equal(ReaderNavigation.Allow, ReaderNavigationPolicy.Decide(uri, isUserInitiated: false));

    [Fact]
    public void The_render_file_for_large_messages_loads()
    {
        var file = new Uri(@"C:\Users\me\AppData\Local\Aster\render\message.html");

        Assert.Equal(ReaderNavigation.Allow, ReaderNavigationPolicy.Decide(file.AbsoluteUri, false, file));
        Assert.Equal(ReaderNavigation.Block, ReaderNavigationPolicy.Decide("file:///C:/Windows/win.ini", false, file));
    }

    [Theory]
    [InlineData("https://evil.example.com/")]
    [InlineData("http://tracker.example.com/open?id=1")]
    [InlineData("mailto:someone@example.com")]
    [InlineData("file:///C:/Windows/win.ini")]
    public void Nothing_opens_without_a_click(string uri) =>
        Assert.Equal(ReaderNavigation.Block, ReaderNavigationPolicy.Decide(uri, isUserInitiated: false));

    [Theory]
    [InlineData("https://example.com/page")]
    [InlineData("http://example.com/page")]
    [InlineData("mailto:someone@example.com")]
    public void Clicked_links_open_outside_the_reader(string uri) =>
        Assert.Equal(ReaderNavigation.OpenExternally, ReaderNavigationPolicy.Decide(uri, isUserInitiated: true));

    [Theory]
    [InlineData("file:///C:/Windows/System32/calc.exe")]
    [InlineData("javascript:alert(1)")]
    [InlineData("ms-settings:privacy")]
    [InlineData("data:text/html,<p>x</p>")]
    [InlineData("not a uri")]
    public void Clicked_links_to_anything_else_are_blocked(string uri) =>
        Assert.Equal(ReaderNavigation.Block, ReaderNavigationPolicy.Decide(uri, isUserInitiated: true));
}
