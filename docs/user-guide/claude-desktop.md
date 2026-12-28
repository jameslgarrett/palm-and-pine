# Claude Desktop

The app includes an MCP server, `mcp`, which lets Claude Desktop read and change your meal planning while you talk to it.
It answers only someone who shows a key that a member of the household made, with [one exception](#who-can-use-it) for
sending a photo.

## Connect it

<img src="images/claude-desktop-key.jpg" width="260" alt="Household settings with a new key inside the settings for Claude Desktop, and buttons to copy, replace or turn it off">

Do this on the computer that runs both the app and Claude Desktop. It needs Node, which the app needs too. If the app is
[on a server](server.md), any computer with Claude Desktop and Node will do: the settings then have the server's address.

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
  site? Write it in **Notes for the Planner** under [Household](household.md#preferences), and Claude reminds you. Tell Claude when you have, and it records what you bought and [what it cost](groceries.md#what-you-spend). That also takes
  items you sent with a [voice or camera shortcut](groceries.md#by-voice-or-camera) off your lists.

- "What goes with Friday's dinner, from what we have?" Claude reads your [home bar](household.md#home-bar), who is at the
  table that evening, and the drinks you already [kept with the recipe](recipes.md#pair-a-drink). It can only read these. To
  change the bar, keep a drink with a recipe or put a bottle on the grocery list, use the app.

- "What is left of our grocery budget?" It knows the [budget](groceries.md#what-you-spend) you set, and what you bought.
- "Here is the receipt from today", with a photo. Claude adds it to [what you spend](groceries.md#what-you-spend). See
  [a receipt](#a-receipt).

- "What did we spend on groceries last month?" Claude adds up the purchases that you, others in your household or Claude put in.

- "Here are the aisle signs of our store", with a photo, or "The rice is in aisle 7 and the milk along the back wall." See
  [the aisles of a store](#the-aisles-of-a-store).

Plans, recipes and lists made this way appear in the app right away, and the other way round.

## The aisles of a store

[Sorting the list by aisle](groceries.md#sort-the-list-by-aisle) takes the aisle of each item. Claude can fill in many at once:

1. Take a photo of the signs above the aisles, or of the store's own map or directory.
2. Drop it into the chat and say which store it is: "These are the aisles at Walmart. Save them for what we buy."
3. Claude looks up what was on your grocery lists of the last eight weeks and has no aisle yet, finds the sign for each item, and
   saves them. It is told to ask you about anything it isn't sure of, and never to guess.

You can also just say it: "Olives moved to aisle 9", "All the produce is at the entrance", "Forget where the rice was".

- **Check what it saved.** Claude lists it, and in the app the aisle is next to each item. Correct one under **Set Aisles**, or tell
  Claude.
- **The photo stays in your chat.** Only the items and their aisles are saved in the app.
- **It is there for every later list,** for your whole household. An open list shows it within 15 seconds.
- **The store has to be in the app.** Claude can't add one. Do that under [your stores](groceries.md#your-stores).

## A receipt

After a trip to the store, take a photo of the receipt, drop it into the chat and say "Add this receipt". Claude passes on:

- **The store, the day and the total,** which is what counts in [What You Spend](groceries.md#what-you-spend). An old receipt counts in its own month,
  up to 12 months back. Claude is told to ask you when it can't read one of them, and never to guess.
- **What you bought, with the prices.** Tap the purchase in the app to see it. What was on your grocery list
  [from a shortcut](groceries.md#by-voice-or-camera) under the same name comes off the list, unless somebody asked for it after that day.

**A receipt counts once.** When a purchase in that store, on that day and for that amount is there already, for example because
you typed it in the app, Claude asks before it adds another one. **The photo stays in your chat.** To correct something, remove the
purchase in the app and show Claude the receipt again.

## A photo for a recipe

A recipe can have [a photo of your own](recipes.md#use-your-own-photo), which shows instead of the picture from its web page.
You add it in the recipe's form, or you ask Claude: "Use `lemon-chicken.jpg` in my Pictures folder as the photo of the lemon
chicken." A recipe has one photo of its own, so a new one takes the place of the one it has. Claude can remove it again.

How the photo gets to the app depends on what Claude can do where you use it.
[Claude Desktop setup](../claude-desktop.md#weekly-use) says how to connect Claude Code with your key.

| The photo is | Claude uses | Works in |
| --- | --- | --- |
| A file on your computer | `get_recipe_photo_upload_link`, then it sends the file to that link | Claude with a command line, such as Claude Code |
| A small picture that a program already holds | `set_recipe_photo` with the picture itself | Scripts and other tools that call the MCP server |

- **A photo that you only drop into a chat may not get there.** Claude sees it, but in a chat it often has no way to pass the
  file itself on to a tool. If Claude says so, add the photo in the recipe's form.
- **Only JPEG files of up to 5 MB.** Claude is told why the app refused another file, such as an iPhone's HEIC photo, and can
  turn it into a JPEG first.
- **The app keeps the photo as large as Claude sends it.** The form makes a photo smaller first, and here nothing does. Ask
  Claude to do it for a large photo: 1600 pixels on its longest side is plenty.
- **Where and when you took it isn't kept** here either. The app takes what the camera saved with the photo out of the file,
  except which way up it is.
- **A link takes one photo.** It is good for 15 minutes, and stops working once the recipe's photo has changed. Claude asks
  for a new one when it needs to.
- **For a picture on a web page,** give Claude the recipe's link. The page's picture comes with the recipe.

## The tools behind it

| For | Tools |
| --- | --- |
| Knowing your household | `get_profile`, `get_staples`, `get_recent_meals`, `get_meeting_nights`, `get_dinner_guests`, `get_food_to_use_up` |
| Drinks | `get_home_bar`, `get_drinkers` |
| Recipes | `search_recipes`, `get_recipe`, `upsert_recipe` |
| A recipe's own photo | `set_recipe_photo`, `get_recipe_photo_upload_link`, `remove_recipe_photo` |
| Plans | `save_plan`, `review_meal_plan` |
| Where things are | `get_aisles`, `save_aisles` |
| Groceries and orders | `get_needed_items`, `get_pending_camera_items`, `build_shopping_list`, `review_grocery_list`, `record_order` |
| What you spend | `record_order`, `get_spending` |

`get_meeting_nights` answers with the [busy evenings](household.md#busy-evenings) of a week. Without a connected calendar, Claude asks
you about them. `get_dinner_guests` answers with the [guests](household.md#guests) who come for dinner that week, and what each of
them likes, dislikes and can't eat. `get_staples` answers with your [regular items](groceries.md#regular-items) and when each is
due next. `get_recent_meals` leaves out what was on a plan that another one replaced.

`get_home_bar` answers with your [home bar](household.md#home-bar), shelf by shelf. `get_drinkers` answers with who the drinks
are for: your family, or for the date of a dinner whoever is home that day and the guests of that evening. For each person it
says whether **21+** is ticked and what their **Drink Notes** are, and it tells Claude to suggest only drinks without alcohol
when nobody at the table has **21+** ticked. Here it is Claude that keeps to this and that works out what you are missing. In
[Pair a Drink](recipes.md#pair-a-drink) the app checks both itself.

`save_plan` answers with the meals that somebody [can't eat or doesn't like](planning.md#when-somebody-cant-eat-a-meal), as the
app shows them, so Claude can tell you and offer another one.

`get_recipe` also gives the drinks kept with a recipe, and `review_meal_plan` says which recipe each meal is, so Claude can
look them up for a planned dinner.

`get_recipe` and `search_recipes` give a recipe's [nutrition per serving](recipes.md#nutrition-per-serving), when it is known.
`save_plan` and `review_meal_plan` add it up for [each day](planning.md#carbs-and-calories), and `get_profile` has your carb goal, so Claude
can keep to it. `search_recipes` looks at names and [ingredients](recipes.md#find-a-recipe), and says which ingredient it found. It also says whose
[favorite](recipes.md#find-a-recipe) a recipe is, and can list only the favorites, and who [would or wouldn't](planning.md#say-how-it-was) have it again.
`get_food_to_use_up` is your list of [food to use up](planning.md#use-up-whats-left), with its use-by date and the meal that uses each.

## Who can use it

Your key is your own. It opens the household you made it in, and can read and change that household's recipes, plans and
groceries. Don't share it: everyone in the household can make their own.

**Replace Key** makes a new one, and **Turn Off Key** removes it. Both stop the old key at once. So does removing you from
the household. Changing your password does not.

One thing works without a key: the link that Claude gets, with your key, for sending a photo file. Whoever has that link can
give that one recipe a photo, and nothing else. It shows nothing of your household: it answers with the recipe's name, and
only once a photo has arrived.
