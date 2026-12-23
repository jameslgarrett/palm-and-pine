using System.Text.Json;
using Aspire.Hosting.ApplicationModel;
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
            var connectionString = await database.Resource.GetConnectionStringAsync(context.CancellationToken)
                ?? throw new InvalidOperationException("The database has no address yet.");
            var seeded = await Scenarios.PlantAsync(context.Arguments.GetString("scenario")!, connectionString, context.CancellationToken);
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
                    Options = [.. Scenarios.All.Select(s => KeyValuePair.Create(s.Key, s.Value))],
                },
            ],
            // The API makes the tables when it starts, so there is nothing to save into before it is healthy.
            UpdateState = context => context.ResourceSnapshot.HealthStatus == HealthStatus.Healthy ? ResourceCommandState.Enabled : ResourceCommandState.Disabled,
        });
}
