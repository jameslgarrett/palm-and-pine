using Aspire.Hosting;
using Aspire.Hosting.Testing;
using YamlDotNet.RepresentationModel;

namespace MealPlanner.UnitTests;

/// <summary>The Docker Compose file that `aspire publish` writes for a server. Nothing is started or built.</summary>
public sealed class ServerTests(PublishedFiles files) : IClassFixture<PublishedFiles>
{
    [Fact]
    public void A_server_runs_these_and_nothing_else() =>
        Assert.Equal(["apiservice", "cache", "mcp", "postgres"], files.Services.Keys.Order());

    /// <summary>Its name is where the saved data is. With another one, an update starts with an empty database.</summary>
    [Fact]
    public void The_data_is_always_in_the_same_place()
    {
        Assert.Equal("palm-and-pine", files.Text("name"));
        Assert.Equal(["home", "postgres-data"], files.Names("volumes"));
        Assert.Equal(("postgres-data", "/var/lib/postgresql"), files.Volume("postgres"));
        Assert.Equal(("home", "/home/app"), files.Volume("apiservice"));   // Claude's sign-in, and what seals people's own
    }

    /// <summary>The only way in is the server's own web server, which adds https.</summary>
    [Fact]
    public void Nothing_can_be_reached_from_outside()
    {
        Assert.All(files.Services.Values, s => Assert.False(s.Children.ContainsKey("ports")));
        Assert.Equal(["apiservice", "mcp"], files.Services.Where(s => PublishedFiles.List(s.Value, "networks").Contains("edge")).Select(s => s.Key).Order());
        Assert.Equal("palm-and-pine-app", files.Services["apiservice"].Children["container_name"].ToString());
        Assert.Equal("palm-and-pine-mcp", files.Services["mcp"].Children["container_name"].ToString());
    }

    /// <summary>Without it everybody seems to come from the web server, and ten wrong passwords by anyone would lock out all (WrongPasswords).</summary>
    [Fact]
    public void The_app_knows_where_somebody_really_comes_from() =>
        Assert.Equal("true", files.Services["apiservice"]["environment"]["ASPNETCORE_FORWARDEDHEADERS_ENABLED"].ToString());

    [Theory]
    [InlineData("postgres")]
    [InlineData("cache")]
    [InlineData("apiservice")]
    [InlineData("mcp")]
    public void Every_service_has_a_limit_a_check_and_comes_back_by_itself(string name)
    {
        var service = files.Services[name];

        Assert.Matches("^[0-9]+[MG]$", service["deploy"]["resources"]["limits"]["memory"].ToString());
        Assert.NotEmpty(PublishedFiles.List((YamlMappingNode)service["healthcheck"], "test"));
        Assert.Equal("unless-stopped", service["restart"].ToString());
        Assert.Equal("10m", service["logging"]["options"]["max-size"].ToString());
    }

    /// <summary>A server's clock is set to UTC, and there the day is over before dinner is.</summary>
    [Theory]
    [InlineData("apiservice")]
    [InlineData("mcp")]
    public void The_kitchen_has_a_time_zone_of_its_own(string name) =>
        Assert.Equal("${TIME_ZONE}", files.Services[name]["environment"]["Kitchen__TimeZone"].ToString());

    /// <summary>The files can be passed on, so what is secret has a name in there and no value.</summary>
    [Fact]
    public void No_secret_is_written_down()
    {
        foreach (var name in new[] { "POSTGRES_PASSWORD", "CACHE_PASSWORD", "STARTER_PASSWORD", "B2_APPLICATION_KEY" })
            Assert.Contains($"{name}=", files.Settings);
    }
}

public sealed class PublishedFiles : IAsyncLifetime
{
    private readonly string _folder = Directory.CreateTempSubdirectory("published-").FullName;
    private YamlMappingNode _file = [];

    public Dictionary<string, YamlMappingNode> Services { get; private set; } = [];

    /// <summary>The lines of the `.env` file, without what explains them.</summary>
    public string[] Settings { get; private set; } = [];

    public async ValueTask InitializeAsync()
    {
        // What a computer at home may have saved for its own copy must not end up on a server.
        await using var builder = await DistributedApplicationTestingBuilder.CreateAsync<Projects.MealPlanner_AppHost>(
            ["--operation", "publish", "--step", "publish", "--output-path", _folder, "DEV_TUNNEL=our-tunnel", "ANALYTICS=true", "SEED_COMMAND=true", "WEB_PORT=18116"]);
        await using var app = await builder.BuildAsync();
        await app.RunAsync().WaitAsync(TimeSpan.FromMinutes(1));

        var yaml = new YamlStream();
        yaml.Load(new StringReader(await File.ReadAllTextAsync(Path.Combine(_folder, "docker-compose.yaml"))));
        _file = (YamlMappingNode)yaml.Documents[0].RootNode;
        Services = ((YamlMappingNode)_file["services"]).Children.ToDictionary(s => s.Key.ToString(), s => (YamlMappingNode)s.Value);
        Settings = [.. (await File.ReadAllLinesAsync(Path.Combine(_folder, ".env"))).Where(l => l.Length > 0 && !l.StartsWith('#'))];
    }

    public string Text(string name) => _file[name].ToString();

    public string[] Names(string name) => [.. ((YamlMappingNode)_file[name]).Children.Keys.Select(k => k.ToString()).Order()];

    public static string[] List(YamlMappingNode node, string name) => [.. ((YamlSequenceNode)node[name]).Select(n => n.ToString())];

    /// <summary>The one volume of this service: its name, and where the service finds it.</summary>
    public (string Name, string Folder) Volume(string service)
    {
        var volume = Assert.Single((YamlSequenceNode)Services[service]["volumes"]);
        return (volume["source"].ToString(), volume["target"].ToString());
    }

    public ValueTask DisposeAsync()
    {
        Directory.Delete(_folder, recursive: true);
        return ValueTask.CompletedTask;
    }
}
