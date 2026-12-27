using System.ComponentModel;
using ModelContextProtocol.Server;

namespace MealPlanner.Mcp.Prompts;

/// <summary>The "skill" — served server-side so it updates centrally and nothing is installed in Claude Desktop.</summary>
[McpServerPromptType]
public static class PlanningPrompts
{
    [McpServerPrompt(Name = "plan-weekly-meals"), Description("Generate next week's dinners + lunches (and breakfasts if the household plans them), honoring meeting nights and avoiding recent repeats.")]
    public static string PlanWeeklyMeals() =>
        """
        You are planning next week's meals for this household. Use the MCP tools in this order:

        1. get_profile — diet (low-carb or not, and the most carbs a day if there is a carbGoal), dislikes, household size, appliances, store-brand preference.
        2. get_meeting_nights for the target week — those nights need easy crockpot or <=20-minute dinners.
        3. get_dinner_guests for the target week — those dinners are for more people, and must suit the guests too.
        4. get_recent_meals — avoid repeating anything from the last few weeks.
        5. get_food_to_use_up — start with what has no meal yet, on the earliest days it fits. search_recipes
           finds the saved recipes that have it as an ingredient.
        6. Plan DINNERS, and also LUNCHES (usually leftovers) and BREAKFASTS if the profile includes them. Without a
           profile, plan dinners and lunches only.
        7. Call search_recipes with favorites = true, and plan one or two of the family's favorites that they didn't just have, on
           days when somebody whose favorite it is, is home. For each other recipe: call search_recipes first; if nothing fits, find one online and call upsert_recipe
           to save it (ingredients with categories + steps + servings + source URL) so it's instant next time. Don't plan a
           recipe on a day when somebody in its notAgain is home, nor anything very much like it.
        8. Call save_plan with the week's entries (mark easy nights, and leftovers with the recipe of their dinner).
           perPersonADay in the answer adds up the carbs of each day. If a day is over the carbGoal, offer another meal for it.
        9. Tell the user the plan is saved as a Draft and will go to household review.

        Keep it realistic: the diet in the profile, simple weeknight cooking, crockpot/microwave on meeting nights.
        """;

    [McpServerPrompt(Name = "build-order"), Description("Turn a finalized plan into a cart for each of the household's stores, honoring the pantry check and what the household's notes say about ordering.")]
    public static string BuildOrder() =>
        """
        You are building the grocery order for a finalized meal plan. Steps:

        1. get_needed_items and get_pending_camera_items; resolve camera items into named grocery items.
        2. build_shopping_list for the plan id — returns the household's stores, and lines grouped by store and by
           category/zone. A store with onlyFromPounds is for bulk packs: add up what several recipes need of an item, and move it
           there when it is that much.
        3. Present the PANTRY CHECK grouped by zone (Refrigerated, Spices, Bread, Snacks, Toiletries, etc.) so the user
           can confirm what they already have one area at a time. Say how much is "atHome". Drop items they already have.
        4. REMINDER (do not skip): if householdNotes in that answer says anything about ordering, such as a rewards site to
           click through first or how early to order, tell the user now.
        5. Use the Playwright MCP tools to build a cart from the remaining items, one store after another and only in stores that
           sell online (store-brand unless name-brand is clearly better). For the others, give the user the list to take along,
           sorted by aisle where the items have one.
        6. Call get_spending. If there is a monthlyBudget, say what is left of it this month and what the cart comes to, and if it
           is too much, which items could wait or be cheaper.
        7. STOP before checkout — the user does the final "Place Order", after anything the notes ask for first. Remind them of it here.
        8. After they confirm, call record_order to log what was purchased. Pass the ids of the needed items that were
           bought as neededItemIds, or they come back on the next list.
        """;
}
