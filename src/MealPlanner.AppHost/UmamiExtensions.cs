using System.Globalization;
using Aspire.Hosting.ApplicationModel;
using MealPlanner.Domain.Analytics;
using MealPlanner.Seed;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;

/// <summary>What this app adds to Umami: it is ready to use as soon as it runs, and has two commands of its own.</summary>
internal static class UmamiExtensions
{
    private const int MostVisitors = 1_000;

    /// <summary>
    /// Makes the website, the funnels and the goals each time Umami has started. They are written in <see cref="Tracked"/>, so everybody
    /// who starts the app has the same ones, and a change to them is reviewed like any other code.
    /// </summary>
    public static IResourceBuilder<UmamiResource> WithFunnels(this IResourceBuilder<UmamiResource> umami, IResourceBuilder<ParameterResource> password) =>
        umami.OnResourceReady(async (resource, ready, ct) =>
        {
            var log = ready.Services.GetRequiredService<ResourceLoggerService>().GetLogger(resource);
            using var api = await UmamiApi.SignInAsync(resource, password.Resource, ct);
            if (api is null)
            {
                log.LogWarning("Umami has another password than the {Parameter} parameter, so its funnels were not brought up to date.", password.Resource.Name);
                return;
            }
            await api.SetUpAsync(Umami.App, ct);
            log.LogInformation("Umami has the funnels {Funnels}.", string.Join(", ", Tracked.Funnels.Select(f => f.Name)));
        });

    /// <summary>
    /// Funnels are no use for learning while they are empty. This sends a month of people who don't exist, from the dashboard or with
    /// <c>aspire resource umami pretend-visitors</c>. They have a website of their own, so they are never mixed up with real ones.
    /// </summary>
    public static IResourceBuilder<UmamiResource> WithPretendVisitorsCommand(this IResourceBuilder<UmamiResource> umami, IResourceBuilder<ParameterResource> password) =>
        umami.WithCommand("pretend-visitors", "Send Pretend Visitors", async context =>
        {
            if (!int.TryParse(context.Arguments.GetString("visitors"), NumberStyles.None, CultureInfo.InvariantCulture, out var count) || count is < 1 or > MostVisitors)
                return CommandResults.Failure($"Choose 1 to {MostVisitors} visitors.");
            using var api = await UmamiApi.SignInAsync(umami.Resource, password.Resource, context.CancellationToken);
            if (api is null) return CommandResults.Failure($"Umami has another password than the {password.Resource.Name} parameter.");

            await api.SetUpAsync(Umami.Pretend, context.CancellationToken);
            var visits = PretendVisitors.Make(count, DateTimeOffset.UtcNow, Random.Shared);
            var refused = 0;
            foreach (var some in visits.Chunk(Umami.MostAtOnce)) refused += await api.SendAsync(some, Umami.Pretend, context.CancellationToken);
            return refused == 0
                ? CommandResults.Success("They are there.", $"Sent {visits.Count} visits of {count} pretend visitors. They are under \"{Umami.Pretend.Name}\" in Umami.", CommandResultFormat.Text)
                : CommandResults.Failure($"Umami refused {refused} of {visits.Count} visits.");
        },
        new CommandOptions
        {
            Description = "Fills the funnels with a month of people who don't exist, on a website of their own. Real numbers stay as they are.",
            IconName = "PeopleAdd",
            Arguments =
            [
                new InteractionInput { Name = "visitors", Label = "Visitors", InputType = InputType.Number, Required = true, Value = "300", Description = $"How many, up to {MostVisitors}." },
            ],
            UpdateState = OnceHealthy,
        });

    /// <summary>Makes the link to share, with where it is going to be shared in it.</summary>
    public static IResourceBuilder<UmamiResource> WithCampaignLinkCommand(this IResourceBuilder<UmamiResource> umami, string app) =>
        umami.WithCommand("campaign-link", "Make a Campaign Link", context =>
        {
            string Said(string name) => context.Arguments.GetString(name)?.Trim() ?? "";
            var campaign = new Campaign(Said("source"), Said("medium"), Said("campaign"));
            return Task.FromResult(
                !campaign.IsUsable ? CommandResults.Failure(Campaign.Rules)
                : !Uri.TryCreate(Said("link"), UriKind.Absolute, out var link) || link.Scheme is not ("http" or "https") ? CommandResults.Failure("The link has to start with http:// or https://.")
                : CommandResults.Success("Share this link. Umami shows who came with it under UTM.", campaign.AddTo(Said("link")), CommandResultFormat.Text, displayImmediately: true));
        },
        new CommandOptions
        {
            Description = "Adds where you are going to share a link to the link itself, so Umami can tell what brings people.",
            IconName = "Link",
            Arguments =
            [
                new InteractionInput { Name = "link", Label = "Link", InputType = InputType.Text, Required = true, Value = app, Description = "The app's address, or an invitation's." },
                new InteractionInput { Name = "source", Label = "Source", InputType = InputType.Text, Required = true, Placeholder = "newsletter", Description = "Who sends people: a newsletter, a website, a poster." },
                new InteractionInput { Name = "medium", Label = "Medium", InputType = InputType.Text, Required = true, Placeholder = "email", Description = "What kind of link it is: email, social, print." },
                new InteractionInput { Name = "campaign", Label = "Campaign", InputType = InputType.Text, Required = true, Placeholder = "fall-dinners", Description = "What it is for. The same in every place you share it." },
            ],
        });

    private static ResourceCommandState OnceHealthy(UpdateCommandStateContext context) =>
        context.ResourceSnapshot.HealthStatus == HealthStatus.Healthy ? ResourceCommandState.Enabled : ResourceCommandState.Disabled;
}
