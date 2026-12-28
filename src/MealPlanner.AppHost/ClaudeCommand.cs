using Aspire.Hosting.ApplicationModel.Docker;

namespace MealPlanner.AppHost;

/// <summary>
/// The `claude` command for a server. At home the app uses the one on this computer, and an image has none. This image gets the
/// one for Linux from npm, and is only there to be copied from: nothing ever runs in it.
/// </summary>
public sealed class ClaudeCommand(string name) : ContainerResource(name), IResourceWithContainerFiles;

public static class ClaudeCommandExtensions
{
    /// <summary>A fixed version, so that a new version of the app never brings another one by surprise.</summary>
    private const string Version = "2.1.352";

    /// <summary>Puts the `claude` command into the image of this service. Its owner signs in to it on the server.</summary>
    public static IResourceBuilder<T> PublishWithClaudeCommand<T>(this IResourceBuilder<T> service) where T : IContainerFilesDestinationResource
    {
        if (!service.ApplicationBuilder.ExecutionContext.IsPublishMode) return service;

        var claude = service.ApplicationBuilder.AddResource(new ClaudeCommand("claude-command"))
            .WithImage("claude-command")
            .WithDockerfileBuilder(".", context =>
            {
                // Fetched on this computer's own kind of processor for the server's kind, so nothing has to pretend to be the other.
                context.Builder.From("--platform=$BUILDPLATFORM node:24-slim", "fetch")
                    .WorkDir("/fetch")
                    .Arg("TARGETARCH")
                    .Run($"npm pack @anthropic-ai/claude-code-linux-$(echo $TARGETARCH | sed s/amd64/x64/)@{Version} && tar -xzf *.tgz && chmod 755 package/claude");
                context.Builder.From("scratch")
                    .CopyFrom("fetch", "/fetch/package/claude", "/claude");
                return Task.CompletedTask;
            })
            .WithContainerFilesSource("/claude")
            .BuildForServer();
        // As for the web app, which Aspire builds the same way: something to copy from, and no service of its own.
        claude.Resource.Annotations.OfType<DockerfileBuildAnnotation>().Single().HasEntrypoint = false;

        return service.PublishWithContainerFiles(claude, "/usr/local/bin");
    }
}
