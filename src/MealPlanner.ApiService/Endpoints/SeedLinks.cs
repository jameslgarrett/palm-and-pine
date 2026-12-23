using System.Text.Json.Nodes;
using MealPlanner.Domain.Seeding;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace MealPlanner.ApiService.Endpoints;

public static class SeedLinks
{
    /// <summary>
    /// Adds the scenarios of <see cref="SeedWithAttribute"/> to the API's description of itself, as <c>x-seeds</c>. The tests run
    /// in another process and read them there.
    /// </summary>
    public static OpenApiOptions AddSeedLinks(this OpenApiOptions options) => options.AddOperationTransformer((operation, context, _) =>
    {
        var seeds = context.Description.ActionDescriptor.EndpointMetadata.OfType<SeedWithAttribute>()
            .Select(link => (JsonNode)link.Scenario.Name()).ToArray();
        if (seeds.Length > 0) operation.AddExtension("x-seeds", new JsonNodeExtension(new JsonArray(seeds)));
        return Task.CompletedTask;
    });
}
