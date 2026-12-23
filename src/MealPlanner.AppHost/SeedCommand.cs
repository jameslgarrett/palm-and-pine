using System.Text.Json;
using Aspire.Hosting.ApplicationModel;
using MealPlanner.Domain.Seeding;
using MealPlanner.Seed;
using Microsoft.Extensions.Diagnostics.HealthChecks;

/// <summary>
/// Makes a ready-made household to try the app with, from the Aspire dashboard or a terminal:
/// <c>aspire resource apiservice seed --scenario planned-week</c>.
/// </summary>
internal static class SeedCommand
{
    public static IResourceBuilder<T> WithSeedCommand<T>(this IResourceBuilder<T> api, IResourceBuilder<IResourceWithConnectionString> database)
        where T : IResource =>
        api.WithCommand("seed", "Seed a Scenario", async context =>
        {
            var scenario = Seeds.All.Single(s => s.Name == context.Arguments.GetString("scenario")).Scenario;   // Aspire refused any other name
            var connectionString = await database.Resource.GetConnectionStringAsync(context.CancellationToken)
                ?? throw new InvalidOperationException("The database has no address yet.");
            var seeded = await Scenarios.PlantAsync(scenario, connectionString, context.CancellationToken);
            return CommandResults.Success($"Made the household \"{seeded.Household}\".",
                JsonSerializer.Serialize(seeded, JsonSerializerOptions.Web), CommandResultFormat.Json);
        },
        new CommandOptions
        {
            Description = "Makes a new household with a person who can sign in. Nothing that is already there changes.",
            Arguments =
            [
                new InteractionInput
                {
                    Name = "scenario", Label = "Scenario", InputType = InputType.Choice, Required = true,
                    Options = [.. Seeds.All.Select(s => KeyValuePair.Create(s.Name, s.Name))],
                    // Below the choice in the dashboard, and in the terminal with --help, which shows Markdown as it is typed.
                    Description = string.Concat(Seeds.All.Select(s => $"\n- `{s.Name}`: {s.Makes}. Use it when {s.UseWhen}.")) + "\n",
                    EnableDescriptionMarkdown = true,
                },
            ],
            // The API makes the tables when it starts, so there is nothing to save into before it is healthy.
            UpdateState = context => context.ResourceSnapshot.HealthStatus == HealthStatus.Healthy ? ResourceCommandState.Enabled : ResourceCommandState.Disabled,
        });
}
