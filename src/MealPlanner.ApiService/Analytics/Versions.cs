using MealPlanner.Domain.Analytics;
using OpenFeature;
using OpenFeature.Constant;
using OpenFeature.Model;
using OpenFeature.Providers.Ofrep.DependencyInjection;

namespace MealPlanner.ApiService.Analytics;

/// <summary>
/// Which version of something a visitor sees while it has two. OpenFeature is the common way to ask that, whichever program answers.
/// </summary>
public sealed class Versions(IFeatureClient flags)
{
    /// <summary>Always the same answer for the same visitor. A flag is missing when nobody can say, and then the page stays as it was.</summary>
    public async Task<IReadOnlyDictionary<string, string>> ForAsync(string visitor, CancellationToken ct)
    {
        var who = EvaluationContext.Builder().SetTargetingKey(visitor).Build();
        Dictionary<string, string> versions = [];
        foreach (var flag in Tracked.Experiments.Select(e => e.Flag))
        {
            var answer = await flags.GetStringDetailsAsync(flag, "", who, cancellationToken: ct);
            if (answer.ErrorType == ErrorType.None && Experiment.Versions.Contains(answer.Value)) versions[flag] = answer.Value;
        }
        return versions;
    }
}

public static class FlagdSetup
{
    /// <summary>flagd, which Aspire starts next to the app. It speaks OFREP, OpenFeature's own protocol, as other such programs do.</summary>
    public static IServiceCollection AddFlagd(this IServiceCollection services, IConfiguration configuration) => services
        .AddScoped<Versions>()
        .AddOpenFeature(features => features.AddOfrepProvider(ofrep =>
        {
            ofrep.BaseUrl = configuration["Flags:Address"]!;
            ofrep.Timeout = TimeSpan.FromSeconds(1);   // a page waits for it
        }));
}
