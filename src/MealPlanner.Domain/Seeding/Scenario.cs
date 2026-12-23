namespace MealPlanner.Domain.Seeding;

/// <summary>
/// The list of ready-made households. Only what they are called and what they are for: the code that makes them is in
/// tests/MealPlanner.Seed, so it is not part of the running app. docs/user-guide/seeding.md explains how to add one.
/// </summary>
public enum Scenario
{
    [Seed(makes: "This week has two dinners and is open for review",
          useWhen: "you need any plan to work with: its meals, its groceries or its PDFs")]
    PlannedWeek,

    [Seed(makes: "This week's review time ended an hour ago, and nothing has noticed yet",
          useWhen: "you test what happens once the time for the review is over")]
    ReviewOver,
}

/// <summary>What a scenario makes, and when to choose it: the second text continues "Use it when". People see both when they choose one.</summary>
[AttributeUsage(AttributeTargets.Field)]
public sealed class SeedAttribute(string makes, string useWhen) : Attribute
{
    public string Makes => makes;
    public string UseWhen => useWhen;
}

/// <summary>
/// This endpoint can be tried with this scenario. SeedTests does so, without a body, and expects a 200.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public sealed class SeedWithAttribute(Scenario scenario) : Attribute
{
    public Scenario Scenario => scenario;
}
