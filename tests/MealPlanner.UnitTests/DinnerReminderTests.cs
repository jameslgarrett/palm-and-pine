using MealPlanner.ApiService.Notifications;
using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Meals;

namespace MealPlanner.UnitTests;

/// <summary>When somebody hears about a dinner, and what they read. RemindersTests has the rest, with the whole app.</summary>
public sealed class DinnerReminderTests
{
    private static readonly DateOnly Tuesday = new(2026, 12, 29);
    private static readonly TimeZoneInfo Chicago = TimeZoneInfo.FindSystemTimeZoneById("America/Chicago");
    private static readonly TimeOnly Six = new(18, 0);

    [Theory]
    // dinner is at 6 PM
    [InlineData(45, 30, "Tue 16:45", "Start cooking by 5:15 PM")]
    [InlineData(45, 0, "Tue 17:15", "Start cooking by 5:15 PM")]
    [InlineData(53, 15, "Tue 16:50", "Start cooking by 5:05 PM")]               // 5:07, which nobody would say
    [InlineData(375, 60, "Tue 10:45", "Start cooking by 11:45 AM")]
    [InlineData(640, 30, "Mon 21:00", "Start cooking by 7:20 AM tomorrow")]     // 6:50 is too early to hear from a phone
    [InlineData(840, 0, "Mon 21:00", "Start cooking by 4:00 AM tomorrow")]
    [InlineData(1200, 60, "Mon 21:00", "Start cooking by 10:00 PM")]
    public void It_comes_in_time_to_start(int minutes, int early, string at, string title)
    {
        var reminder = Assert.Single(For(new() { Name = "Kim", StartReminder = StartReminder.EveryDinner, StartReminderMinutes = early }, Dinner(minutes)));

        var notice = Notice.Of(reminder, reminder.At);
        Assert.Equal((at, title), (reminder.At.ToString("ddd HH:mm"), notice.Title));
        Assert.EndsWith(at.StartsWith("Mon") ? "dinner is at 6:00 PM tomorrow." : "dinner is at 6:00 PM.", notice.Body);
    }

    [Theory]
    [InlineData(StartReminder.Off, 400, false)]
    [InlineData(StartReminder.SlowDinners, 119, false)]
    [InlineData(StartReminder.SlowDinners, 120, true)]
    [InlineData(StartReminder.EveryDinner, 5, true)]
    [InlineData(StartReminder.EveryDinner, 0, false)]   // the recipe doesn't say how long it takes
    public void Each_person_chooses_which_dinners(StartReminder which, int minutes, bool comes) =>
        Assert.Equal(comes, For(new() { Name = "Kim", StartReminder = which }, Dinner(minutes)).Count == 1);

    [Fact]
    public void Meat_and_fish_are_taken_out_the_evening_before()
    {
        var dinner = Dinner(0, ("Boneless, skinless chicken thighs", ItemCategory.MeatDeli), ("Frozen shrimp, thawed", ItemCategory.Frozen), ("Ground beef (80/20)", ItemCategory.MeatDeli),
            ("Frozen peas", ItemCategory.Frozen), ("Prosciutto", ItemCategory.MeatDeli), ("Chicken broth", ItemCategory.PantryDry));
        dinner.Recipe!.Ingredients.Add(new() { Name = "Bacon", Category = ItemCategory.MeatDeli, Optional = true });

        var reminder = Assert.Single(For(new() { Name = "Kim", ThawReminder = true, ThawReminderTime = new(19, 30) }, dinner));

        Assert.Equal("Mon 19:30", reminder.At.ToString("ddd HH:mm"));
        var notice = Notice.Of(reminder, reminder.At);
        Assert.Equal(("Take out the chicken thighs, shrimp and ground beef tonight", "Tomorrow’s dinner is Supper. Skip this if nothing is frozen."), (notice.Title, notice.Body));
        Assert.Equal(TimeSpan.FromHours(4.5), notice.WorthReadingFor);   // tonight, and not when the phone is back on in the morning
    }

    [Fact]
    public void Nothing_comes_when_there_is_nothing_to_do()
    {
        var kim = new HouseholdMember { Name = "Kim", StartReminder = StartReminder.EveryDinner, ThawReminder = true };
        (string, ItemCategory) chicken = ("Chicken", ItemCategory.MeatDeli);
        MealPlanEntry leftovers = Dinner(45, chicken), lunch = Dinner(45, chicken);
        (leftovers.IsLeftover, lunch.Slot) = (true, MealSlot.Lunch);

        Assert.Equal(2, For(kim, Dinner(45, chicken)).Count);
        Assert.Empty(For(kim, leftovers, lunch));
        Assert.Empty(For(kim, Dinner(0, ("Lentils", ItemCategory.PantryDry))));

        kim.AwayDays = [new() { Date = Tuesday.AddDays(-1) }];
        Assert.NotNull(Assert.Single(For(kim, Dinner(45, chicken))).StartBy);   // not home for the freezer, but for cooking
        kim.AwayDays = [new() { Date = Tuesday }];
        Assert.Empty(For(kim, Dinner(45, chicken)));
    }

    [Theory]
    [InlineData("Crockpot Chicken", "", Appliances.Stove, "Start the crockpot by 11:45 AM")]
    [InlineData("Pulled Pork", "easy, slow cooker", Appliances.Stove, "Start the crockpot by 11:45 AM")]
    [InlineData("Pulled Pork", "", Appliances.CrockPot, "Start the crockpot by 11:45 AM")]
    [InlineData("Pulled Pork", "", Appliances.Stove, "Start cooking by 11:45 AM")]
    public void It_says_what_to_start(string name, string tags, Appliances with, string title)
    {
        var dinner = Dinner(375);
        (dinner.Recipe!.Name, dinner.Recipe.Tags, dinner.Recipe.RequiredAppliances) = (name, [.. tags.Split(", ")], with);

        var reminder = For(new() { Name = "Kim", StartReminder = StartReminder.SlowDinners }, dinner).Single();

        var notice = Notice.Of(reminder, reminder.At);
        Assert.Equal((title, $"{name} takes 6h 15m, and dinner is at 6:00 PM."), (notice.Title, notice.Body));
        Assert.Equal($"/cook/{dinner.RecipeId}?meal={dinner.Id}", notice.Page);
    }

    /// <summary>On March 14, 2027 the clocks in Chicago go from 2 to 3 AM, and there is no 2:30.</summary>
    [Theory]
    [InlineData(18, 600, "Start cooking by 8:00 AM")]
    [InlineData(18, 1020, "Start cooking by 12:00 AM tomorrow")]   // 17 hours before, and the clock says 18
    [InlineData(2, 60, "Start cooking by 1:30 AM tomorrow")]
    public void The_night_that_summer_time_begins_is_an_hour_shorter(int hour, int minutes, string title)
    {
        var dinner = Dinner(minutes);
        dinner.Date = new(2027, 3, 14);
        var reminder = DinnerReminder.For(new() { Name = "Kim", StartReminder = StartReminder.EveryDinner }, [dinner], new(hour, hour == 2 ? 30 : 0), Chicago).Single();
        Assert.Equal(title, Notice.Of(reminder, reminder.At).Title);
    }

    private static List<DinnerReminder> For(HouseholdMember who, params MealPlanEntry[] dinners) => [.. DinnerReminder.For(who, dinners, Six, Chicago)];

    private static MealPlanEntry Dinner(int minutes, params (string Name, ItemCategory Category)[] ingredients)
    {
        var recipe = new Recipe { Name = "Supper", CookMinutes = minutes, Ingredients = [.. ingredients.Select((i, n) => new RecipeIngredient { Name = i.Name, Category = i.Category, Order = n })] };
        return new() { Date = Tuesday, Slot = MealSlot.Dinner, Recipe = recipe, RecipeId = recipe.Id };
    }
}
