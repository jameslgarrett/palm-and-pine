using Aspire.Hosting.DevTunnels;

namespace MealPlanner.Tests;

/// <summary>The app model itself: what the AppHost starts, and that the tests really are isolated.</summary>
public sealed class AppHostTests(MealPlannerApp app)
{
    [Fact]
    public void Test_database_is_never_a_saved_one() =>
        Assert.DoesNotContain(app.Resources, r => r.Annotations.OfType<ContainerMountAnnotation>().Any());

    [Theory]
    [InlineData("postgres")]
    [InlineData("mealplannerdb")]
    [InlineData("cache")]
    [InlineData("apiservice")]
    [InlineData("mcp")]
    [InlineData("web")]
    public async Task Every_resource_becomes_healthy(string name)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ready = await app.App.ResourceNotifications.WaitForResourceHealthyAsync(name, timeout.Token);
        Assert.Equal(KnownResourceStates.Running, ready.Snapshot.State?.Text);
    }

    [Theory]
    [InlineData("apiservice")]
    [InlineData("mcp")]
    [InlineData("web")]
    public void Our_own_services_have_a_health_check(string name) =>
        Assert.NotEmpty(app.Resources.Single(r => r.Name == name).Annotations.OfType<HealthCheckAnnotation>());

    /// <summary>The address is in Claude Desktop's settings. (While testing, Aspire hands out other ports than the model says.)</summary>
    [Fact]
    public void The_MCP_server_keeps_the_address_that_Claude_Desktop_knows() =>
        Assert.Equal(5073, app.Resources.Single(r => r.Name == "mcp").Annotations.OfType<EndpointAnnotation>().Single(e => e.Name == "http").Port);

    /// <summary>A password written down in the repo would open every copy of the app.</summary>
    [Fact]
    public async Task The_first_accounts_password_is_made_up_and_kept_secret()
    {
        var password = Assert.Single((await ModelAsync()).OfType<ParameterResource>(), p => p.Name == "starter-password");

        Assert.True(password.Secret);
        Assert.NotNull(password.Default);   // what makes one up, so nobody is asked for it
    }

    /// <summary>The copy a family uses starts the same way, so it must not have the command by accident.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true, "SEED_COMMAND=true")]
    public async Task Making_ready_made_households_is_off_unless_asked_for(bool on, params string[] settings)
    {
        var commands = (await ModelAsync(settings)).SelectMany(r => r.Annotations.OfType<ResourceCommandAnnotation>());
        Assert.Equal(on, commands.Any(c => c.Name == "seed"));
    }

    /// <summary>Nobody is counted in a family's app because of a setting that somebody forgot.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true, "ANALYTICS=true")]
    public async Task Umami_is_off_unless_asked_for(bool on, params string[] settings)
    {
        var resources = await ModelAsync(settings);

        Assert.Equal(on, resources.OfType<UmamiResource>().Any());
        Assert.Equal(on, resources.Any(r => r.Name == "umamidb"));
        Assert.Equal(on, resources.OfType<FlagdResource>().Any());
    }

    [Fact]
    public async Task Umami_has_a_password_of_its_own_and_nobody_waits_for_it()
    {
        var resources = await ModelAsync("ANALYTICS=true");

        var password = Assert.Single(resources.OfType<ParameterResource>(), p => p.Name == "umami-password");
        Assert.True(password.Secret);
        Assert.NotNull(password.Default);
        Assert.DoesNotContain(resources.SelectMany(r => r.Annotations.OfType<WaitAnnotation>()), w => w.Resource is UmamiResource or FlagdResource);
    }

    /// <summary>Whoever can't sign in as master admin needs it, so it is there without asking for it.</summary>
    [Fact]
    public async Task Aspire_can_always_reset_a_password()
    {
        var api = (await ModelAsync()).Single(r => r.Name == "apiservice");
        Assert.Contains("password-link", api.Annotations.OfType<ResourceCommandAnnotation>().Select(c => c.Name));
    }

    /// <summary>Planning is the only thing that needs it, so without this nobody hears of it before the first plan fails.</summary>
    [Fact]
    public async Task Aspire_checks_that_the_claude_command_is_there()
    {
        var command = Assert.Single((await ModelAsync()).Single(r => r.Name == "apiservice").Annotations.OfType<RequiredCommandAnnotation>());

        Assert.Equal("claude", command.Command);
        Assert.StartsWith("https://", command.HelpLink);   // how to install it
    }

    [Fact]
    public async Task A_named_tunnel_leads_to_the_web_app_only_and_lets_in_only_its_owner()
    {
        var resources = await ModelAsync("DEV_TUNNEL=our-tunnel");

        var tunnel = Assert.Single(resources.OfType<DevTunnelResource>());
        Assert.Equal("our-tunnel", tunnel.TunnelId);
        Assert.False(tunnel.Options.AllowAnonymous);
        var port = Assert.Single(resources.OfType<DevTunnelPortResource>());
        Assert.Equal("tunnel-web-http", port.Name);   // the http endpoint of web
        Assert.NotEqual(true, port.Options.AllowAnonymous);
        Assert.Contains(tunnel.Annotations.OfType<WaitAnnotation>(), w => w.Resource.Name == "web");   // no way in before there is an app
    }

    /// <summary>A tunnel has one host at a time, so a second copy that opened it would cut off whoever is using the first.</summary>
    [Theory]
    [InlineData("DEV_TUNNEL=")]
    [InlineData("DEV_TUNNEL=our-tunnel", "WEB_PORT=18116")]
    public async Task There_is_no_tunnel_unless_asked_for_and_never_from_a_second_copy(params string[] settings) =>
        Assert.Empty((await ModelAsync(settings)).OfType<DevTunnelResource>());

    [Fact]
    public void The_tests_never_open_a_tunnel() => Assert.Empty(app.Resources.OfType<DevTunnelResource>());

    /// <summary>The app must start without them, and a try-out copy must not write into the family's bucket.</summary>
    [Theory]
    [InlineData(4)]
    [InlineData(0, "WEB_PORT=18116")]
    [InlineData(4, "WEB_PORT=18116", "BACKBLAZE=true")]
    public async Task Backblaze_has_four_optional_settings_but_not_in_a_second_copy(int count, params string[] settings)
    {
        var parameters = (await ModelAsync(settings)).OfType<ParameterResource>().Where(p => p.Name.StartsWith("b2-")).ToList();

        Assert.Equal(count, parameters.Count);
        Assert.All(parameters, p => Assert.False(p.Required));
        Assert.All(parameters, p => Assert.Equal(p.Name == "b2-application-key", p.Secret));   // the only one to hide
    }

    /// <summary>This computer may have the settings of a real bucket saved. The tests bring their own.</summary>
    [Fact]
    public async Task The_tests_never_reach_a_real_bucket()
    {
        var api = await app.App.ResourceNotifications.WaitForResourceHealthyAsync("apiservice", TestContext.Current.CancellationToken);
        var settings = api.Snapshot.EnvironmentVariables.Where(v => v.Name.StartsWith("Backblaze__")).ToDictionary(v => v.Name, v => v.Value);

        Assert.StartsWith("http://localhost:", settings["Backblaze__Endpoint"]);
        Assert.Equal((MealPlannerApp.BackblazeBucket, "stand-in", "stand-in-key"),
            (settings["Backblaze__Bucket"], settings["Backblaze__KeyId"], settings["Backblaze__ApplicationKey"]));
    }

    /// <summary>The app must start without it, and a second copy isn't the one behind the family's address.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(0, "WEB_PORT=18116")]
    [InlineData(1, "WEB_PORT=18116", "REMOTE_ADDRESS=true")]
    public async Task The_address_away_from_home_is_an_optional_setting_but_not_in_a_second_copy(int count, params string[] settings)
    {
        var parameters = (await ModelAsync(settings)).OfType<ParameterResource>().Where(p => p.Name == "remote-address").ToList();

        Assert.Equal(count, parameters.Count);
        Assert.All(parameters, p => Assert.False(p.Required));
        Assert.All(parameters, p => Assert.False(p.Secret));   // it is the start of every link that is sent
    }

    /// <summary>This computer may have its own address saved. A link from a test starts with an example.</summary>
    [Fact]
    public async Task The_tests_never_put_this_computers_address_in_a_link()
    {
        var api = await app.App.ResourceNotifications.WaitForResourceHealthyAsync("apiservice", TestContext.Current.CancellationToken);

        Assert.Equal(MealPlannerApp.RemoteAddress, api.Snapshot.EnvironmentVariables.Single(v => v.Name == "RemoteAccess__Address").Value);
    }

    /// <summary>What the AppHost would start with these settings. Nothing is started.</summary>
    private static async Task<IReadOnlyList<IResource>> ModelAsync(params string[] settings)
    {
        await using var builder = await DistributedApplicationTestingBuilder.CreateAsync<Projects.MealPlanner_AppHost>(settings);
        return [.. builder.Resources];
    }
}
