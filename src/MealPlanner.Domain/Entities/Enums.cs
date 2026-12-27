namespace MealPlanner.Domain.Entities;

/// <summary>Physical kitchen/store zone — drives grouped pantry-checks and shopping lists.</summary>
public enum ItemCategory
{
    Other = 0,
    Refrigerated,
    Frozen,
    Produce,
    MeatDeli,
    BreadBakery,
    PantryDry,
    SpicesSeasonings,
    Snacks,
    Beverages,
    ToiletriesHousehold,
}

/// <summary>Stored as numbers, so a new slot goes at the end. Sort by <see cref="MealSlots.DayOrder"/>, not by value.</summary>
public enum MealSlot { Dinner = 0, Lunch = 1, Breakfast = 2 }

public static class MealSlots
{
    /// <summary>Sorts a day's meals in the order they are eaten.</summary>
    public static int DayOrder(this MealSlot slot) => slot switch
    {
        MealSlot.Breakfast => 0,
        MealSlot.Lunch => 1,
        _ => 2,
    };
}

/// <summary>Whether somebody would have a recipe again.</summary>
public enum Verdict { NotAgain = 0, Fine = 1, Again = 2 }

public enum PlanStatus { Draft = 0, InReview = 1, Finalized = 2, Ordered = 3, Archived = 4 }

/// <summary>Custom: someone in the household added or edited it in the app, so no clean-up may remove it.</summary>
public enum RecipeOrigin { Manual = 0, Custom = 1, WebCaptured = 2 }

/// <summary>Drink: what a drink still takes, sent from Pair a Drink. The others come from a shortcut.</summary>
public enum NeededItemSource { Manual = 0, Voice = 1, CameraBarcode = 2, CameraPhoto = 3, Review = 4, Drink = 5 }

/// <summary>
/// Pending: nobody has bought it yet, whether or not it is on a list (that is <see cref="NeededItem.ShoppingListLineId"/>).
/// Resolved: somebody checked it off as something the household has. Ordered: it was in an order that was recorded.
/// </summary>
public enum NeededItemStatus { Pending = 0, Resolved = 1, AddedToList = 2, Ordered = 3, Dismissed = 4 }

public enum SuggestionType { AddItem = 0, ProposeReplacement = 1 }

public enum SuggestionStatus { Pending = 0, Accepted = 1, Rejected = 2 }

/// <summary>Which dinners somebody wants to be told to start.</summary>
public enum StartReminder { Off = 0, SlowDinners = 1, EveryDinner = 2 }

[System.Flags]
public enum Appliances
{
    None = 0,
    CrockPot = 1,
    Blender = 2,
    Stove = 4,
    Microwave = 8,
}
