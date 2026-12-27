using MealPlanner.ApiService.Endpoints;

namespace MealPlanner.UnitTests;

/// <summary>What whoever runs the app gave as its address away from home, and what a link for a guest then starts with.</summary>
public sealed class SecretLinkTests
{
    [Theory]
    [InlineData("https://dinner.example.com", "https://dinner.example.com")]
    [InlineData("  https://dinner.example.com/  ", "https://dinner.example.com")]
    [InlineData("dinner.example.com", "https://dinner.example.com")]                             // clear enough
    [InlineData("dinner.example.com:8443", "https://dinner.example.com:8443")]
    [InlineData("https://Dinner.Example.com/guests?week=1#top", "https://dinner.example.com")]   // the link adds its own page
    [InlineData("https://dinner.example.com:8443/", "https://dinner.example.com:8443")]
    [InlineData("https://dinner.example.com:443", "https://dinner.example.com")]
    [InlineData("https://203.0.113.7", "https://203.0.113.7")]
    [InlineData("https://[2001:db8::7]:8443", "https://[2001:db8::7]:8443")]
    [InlineData("https://bücher.example", "https://xn--bcher-kva.example")]                      // as a phone's keyboard can't type it
    public void A_link_starts_with_the_address_and_nothing_after_it(string typed, string address) =>
        Assert.Equal(address, SecretLinks.RemoteAddress(typed));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("http://dinner.example.com")]   // what the link opens could be read on the way
    [InlineData("ftp://dinner.example.com")]
    [InlineData("https://")]
    [InlineData("our address")]
    [InlineData("https://dinner example.com")]
    [InlineData("https://someone:secret@dinner.example.com")]   // a link that is passed on carries no password
    [InlineData("someone@example.com")]                         // an email address is not where the app is
    [InlineData("mailto:someone@example.com")]
    public void Anything_else_is_no_address_and_links_start_as_before(string? typed) => Assert.Null(SecretLinks.RemoteAddress(typed));
}
