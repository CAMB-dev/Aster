using Aster.Core;

namespace Aster.Core.Tests;

public class AddressListTests
{
    [Fact]
    public void Parses_commas_semicolons_names_and_quoted_commas()
    {
        Assert.True(AddressList.TryParse("ann@x.com;  \"Doe, John\" <john@y.com>, Bob <bob@z.com>;", out var list, out var invalid));

        Assert.Null(invalid);
        Assert.Equal(
            [new MailAddress("", "ann@x.com"), new MailAddress("Doe, John", "john@y.com"), new MailAddress("Bob", "bob@z.com")],
            list);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ; , ")]
    public void Empty_input_is_an_empty_list(string? text)
    {
        Assert.True(AddressList.TryParse(text, out var list, out _));
        Assert.Empty(list);
    }

    [Fact]
    public void Reports_the_first_bad_address()
    {
        Assert.False(AddressList.TryParse("ann@x.com, not an address, bob@y.com", out _, out var invalid));
        Assert.Equal("not an address", invalid);
    }

    [Fact]
    public void Format_round_trips()
    {
        var text = AddressList.Format([new MailAddress("Doe, John", "john@y.com"), new MailAddress("", "ann@x.com")]);

        Assert.True(AddressList.TryParse(text, out var list, out _));
        Assert.Equal(["john@y.com", "ann@x.com"], list.Select(a => a.Address));
    }
}
