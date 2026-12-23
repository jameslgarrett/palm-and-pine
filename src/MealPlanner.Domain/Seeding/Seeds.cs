using System.Reflection;
using System.Text.Json;

namespace MealPlanner.Domain.Seeding;

public sealed record SeedInfo(Scenario Scenario, string Name, string Makes, string UseWhen);

public static class Seeds
{
    /// <summary>Every scenario, in the order of <see cref="Scenario"/>.</summary>
    public static readonly IReadOnlyList<SeedInfo> All =
    [
        .. from scenario in Enum.GetValues<Scenario>()
           let about = typeof(Scenario).GetField($"{scenario}")!.GetCustomAttribute<SeedAttribute>()
               ?? throw new InvalidOperationException($"Say what {scenario} makes and when to use it, with [Seed(…)].")
           select new SeedInfo(scenario, scenario.Name(), about.Makes, about.UseWhen),
    ];

    /// <summary>What to type in a terminal: <c>ReviewOver</c> is <c>review-over</c>. Made from the name in the code, so they can't disagree.</summary>
    public static string Name(this Scenario scenario) => JsonNamingPolicy.KebabCaseLower.ConvertName($"{scenario}");
}
