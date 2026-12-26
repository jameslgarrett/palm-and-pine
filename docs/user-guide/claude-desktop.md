# Claude Desktop

The app includes an MCP server, `mcp`, which lets Claude Desktop read and change your meal planning while you talk to it.
It answers only someone who shows a key that a member of the household made.

## Connect it

<img src="images/claude-desktop-key.jpg" width="260" alt="Household settings with a new key inside the settings for Claude Desktop, and buttons to copy, replace or turn it off">

Do this on the computer that runs both the app and Claude Desktop. It needs Node, which the app needs too.

1. In **Household**, under **Claude Desktop**, tap **Make My Key**, then **Copy Settings**. The key is shown only this once.
2. In Claude Desktop, open **Settings**, **Developer**, **Edit Config**. Paste the settings into that file and save it. If it
   already lists other servers, add only the `mealplanner` part to them.
3. Restart Claude Desktop.

[Claude Desktop setup](../claude-desktop.md) has the details: another computer, a second household, and filling a store cart.

## What you can ask for

- "Plan next week, and keep Wednesday quick." Start it with the prompt **plan-weekly-meals**.
- "Save this recipe", with a link. You can also [add it in the app](recipes.md#add-a-recipe).
- "Build the grocery list and go through it with me." Start it with the prompt **build-order**. Claude can then fill a store
  cart in its own browser, and you place the order. What you [removed from the list](groceries.md#take-something-off-the-list)
  isn't bought. Is there something you must not forget first, such as opening a rewards
  site? Write it in **Notes for the Planner** under [Household](household.md#preferences), and Claude reminds you. Tell Claude when you have, and it records what you bought. That also takes
  items you sent with a [voice or camera shortcut](groceries.md#by-voice-or-camera) off your lists.

Plans, recipes and lists made this way appear in the app right away, and the other way round.

## The tools behind it

| For | Tools |
| --- | --- |
| Knowing your household | `get_profile`, `get_staples`, `get_recent_meals`, `get_meeting_nights`, `get_dinner_guests` |
| Recipes | `search_recipes`, `get_recipe`, `upsert_recipe` |
| Plans | `save_plan`, `review_meal_plan` |
| Groceries and orders | `get_needed_items`, `get_pending_camera_items`, `build_shopping_list`, `review_grocery_list`, `record_order` |

`get_meeting_nights` answers with the [busy evenings](household.md#busy-evenings) of a week. Without a connected calendar, Claude asks
you about them. `get_dinner_guests` answers with the [guests](household.md#guests) who come for dinner that week, and what each of
them likes, dislikes and can't eat.

## Who can use it

Your key is your own. It opens the household you made it in, and can read and change that household's recipes, plans and
groceries. Don't share it: everyone in the household can make their own.

**Replace Key** makes a new one, and **Turn Off Key** removes it. Both stop the old key at once. So does removing you from
the household. Changing your password does not.
