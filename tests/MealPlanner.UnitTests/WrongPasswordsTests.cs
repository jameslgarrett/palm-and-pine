using System.Net;
using MealPlanner.ApiService.Endpoints;

namespace MealPlanner.UnitTests;

/// <summary>How many wrong passwords one address may try, and for how long it then has to wait.</summary>
public sealed class WrongPasswordsTests
{
    private const string Home = "203.0.113.7", Elsewhere = "203.0.113.8";
    private readonly Clock _clock = new();

    [Fact]
    public void After_too_many_an_address_waits_until_the_time_is_over()
    {
        var wrong = new WrongPasswords(_clock);
        for (var tries = 0; tries < WrongPasswords.Most; tries++) Assert.Null(wrong.Take(Home));

        _clock.Now += TimeSpan.FromMinutes(2);
        Assert.Equal(TimeSpan.FromMinutes(3), wrong.Take(Home));
        Assert.Null(wrong.Take(Elsewhere));

        _clock.Now += TimeSpan.FromMinutes(3);
        Assert.Null(wrong.Take(Home));
    }

    [Fact]
    public void A_right_password_is_not_counted_and_does_not_wipe_out_the_wrong_ones()
    {
        var wrong = new WrongPasswords(_clock);
        for (var tries = 0; tries < WrongPasswords.Most - 1; tries++) wrong.Take(Home);

        for (var signIns = 0; signIns < 50; signIns++)
        {
            Assert.Null(wrong.Take(Home));
            wrong.GiveBack(Home);
        }

        Assert.Null(wrong.Take(Home));
        Assert.NotNull(wrong.Take(Home));
    }

    [Theory]
    [InlineData("2001:db8:1:2::1", "2001:db8:1:2:ffff::9", true)]    // one home
    [InlineData("2001:db8:1:2::1", "2001:db8:1:3::1", false)]
    [InlineData("203.0.113.7", "::ffff:203.0.113.7", true)]          // written in two ways
    [InlineData("203.0.113.7", "203.0.113.8", false)]
    public void Addresses_of_one_home_count_as_one(string one, string other, bool same) =>
        Assert.Equal(same, WrongPasswords.Address(IPAddress.Parse(one)) == WrongPasswords.Address(IPAddress.Parse(other)));

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
