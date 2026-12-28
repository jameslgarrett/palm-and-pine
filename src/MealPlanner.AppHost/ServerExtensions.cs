using Aspire.Hosting.Docker;
using Aspire.Hosting.Docker.Resources;
using Aspire.Hosting.Docker.Resources.ComposeNodes;
using Aspire.Hosting.Docker.Resources.ServiceNodes;
using Aspire.Hosting.Docker.Resources.ServiceNodes.Swarm;
using Aspire.Hosting.Publishing;

#pragma warning disable ASPIREPIPELINES003   // choosing the processor to build for can still change in a later Aspire

namespace MealPlanner.AppHost;

/// <summary>
/// The app on a server, as one Docker Compose file. `aspire run` uses nothing of this. `aspire publish` writes the file from the
/// same model that `aspire run` starts, and this adds what only a server needs.
/// </summary>
public static class ServerExtensions
{
    /// <summary>The project's name in Docker. It is also the start of the names of its volumes, which hold everything people saved.</summary>
    public const string Project = "palm-and-pine";

    /// <summary>
    /// A network that the server's web server (Caddy, for one) is in too. It is the only way in: no service has a port on the
    /// server itself. It exists before the app does, because other apps on the same server use it as well.
    /// </summary>
    public const string Edge = "edge";

    /// <summary>What the web server passes requests on to. Other apps on the server may have an "apiservice" too.</summary>
    public const string AppHostName = "palm-and-pine-app", McpHostName = "palm-and-pine-mcp";

    public static IResourceBuilder<DockerComposeEnvironmentResource> AddServer(this IDistributedApplicationBuilder builder) =>
        builder.AddDockerComposeEnvironment("server")
            .WithDashboard(enabled: false)   // it would take as much memory as the app, and be one more page to protect
            .ConfigureComposeFile(file =>
            {
                file.Name = Project;
                file.AddNetwork(new Network { Name = Edge, External = true });
                file.AddVolume(new Volume { Name = "home", Driver = "local" });

                // A log that nobody empties fills the disk in the end.
                foreach (var service in file.Services.Values)
                    (service.Restart, service.Logging) = ("unless-stopped", new Logging { Driver = "json-file", Options = new() { ["max-size"] = "10m", ["max-file"] = "3" } });
            })
            .ConfigureEnvFile(settings =>
            {
                foreach (var port in new[] { "APISERVICE_PORT", "MCP_PORT" })
                    if (settings.TryGetValue(port, out var setting)) setting.DefaultValue = "8080";
            });

    /// <summary>
    /// For a small server that runs other apps too: .NET keeps one heap instead of one for each processor, and gives memory back
    /// sooner (from 0 to 9; Microsoft suggests starting at 5 to 7). The log has no line for every question to the database.
    /// </summary>
    public static IResourceBuilder<T> WithSmallServerSettings<T>(this IResourceBuilder<T> service) where T : IResourceWithEnvironment =>
        service.ApplicationBuilder.ExecutionContext.IsRunMode ? service : service
            .WithEnvironment("DOTNET_gcServer", "0")
            .WithEnvironment("DOTNET_GCConserveMemory", "7")
            .WithEnvironment("Logging__LogLevel__Microsoft.EntityFrameworkCore", "Warning")
            .WithEnvironment("Logging__LogLevel__System.Net.Http.HttpClient", "Warning");

    /// <summary>
    /// Builds this image for the server's kind of processor: Intel and AMD, unless SERVER_PLATFORM=linux/arm64 says that it is
    /// Arm. Then the image also runs on a Mac.
    /// </summary>
    public static IResourceBuilder<T> BuildForServer<T>(this IResourceBuilder<T> resource) where T : IComputeResource =>
        resource.WithContainerBuildOptions(options => options.TargetPlatform =
            resource.ApplicationBuilder.Configuration["SERVER_PLATFORM"] == "linux/arm64" ? ContainerTargetPlatform.LinuxArm64 : ContainerTargetPlatform.LinuxAmd64);

    /// <summary>At most this much memory, so that a mistake in this app never takes the server's other apps down with it.</summary>
    public static Service WithMemory(this Service service, string most)
    {
        service.Deploy = new Deploy { Resources = new() { Limits = new ResourceSpec { Memory = most } } };
        return service;
    }

    /// <summary>
    /// Asks a service of ours whether it is up. The images of .NET have no curl, but they do have bash. It answers only after
    /// it has brought the database up to date, so whatever waits for it starts at the right moment.
    /// </summary>
    public static Service WithAliveCheck(this Service service) => service.WithCheck(
        "CMD", "bash", "-c", """exec 3<>/dev/tcp/127.0.0.1/8080 && printf 'GET /alive HTTP/1.0\r\nHost: localhost\r\n\r\n' >&3 && grep -q '^Healthy' <&3""");

    public static Service WithCheck(this Service service, params string[] test)
    {
        service.Healthcheck = new Healthcheck { Test = [.. test], Interval = "15s", Timeout = "5s", Retries = 5, StartPeriod = "90s" };
        return service;
    }

    /// <summary>Starts this service once the others answer, and not already when they have started.</summary>
    public static Service WaitsUntilHealthy(this Service service, params string[] others)
    {
        foreach (var other in others)
            service.DependsOn[other] = new ServiceDependency { Condition = "service_healthy" };
        return service;
    }

    /// <summary>Lets the server's web server reach this service, under a name that no other app has.</summary>
    public static Service BehindWebServer(this Service service, string hostName)
    {
        service.ContainerName = hostName;
        service.Networks.Add(Edge);
        return service;
    }
}
