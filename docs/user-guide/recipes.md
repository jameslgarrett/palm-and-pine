# Recipes and cooking

## Find a recipe

<img src="images/recipes.jpg" width="260" alt="Recipes with search, filters and a heart on each recipe">

**Recipes** (`/recipes`) holds the recipes you added and every recipe Claude has found for your household, including ones it
looked at but didn't plan. Filter by protein, total time (preparation plus cooking), [tag](#tags), your favorites, or the
days you cooked it (**Date Cooked**). Sort by name, quickest, fewest carbs, recently
cooked or most cooked. **Fewest Carbs** is there once a recipe [says how many it has](#nutrition-per-serving).

<img src="images/recipes-by-ingredient.jpg" width="260" alt="A search for chicken onion finds the Crockpot Chicken Fajita Bowls and says With onion"> <img src="images/recipes-use-up.jpg" width="260" alt="Use Up First is on, and the Greek Salad says Uses up Cucumber">

**Search by name or ingredient.** Each word has to be in the recipe's name or in one of its ingredients: "chicken onion" finds a
chicken recipe with onion in it. When the name doesn't say why a recipe is there, it shows the ingredient, like "With onion".
Recipes with the word in their name come first. A soup with chicken broth isn't found for "chicken", only for "chicken broth".

**Use Up First** shows the recipes that use the food you [want to use up](planning.md#use-up-whats-left), and which food that is.
The ones that use the most of it come first. The button is there while that list has something on it.

The search, **Use Up First** and the tags also work where you [pick a week](planning.md#start-a-week) yourself, add a meal or swap one.

Each recipe says how often you [cooked it](#what-you-cooked), and when you last did.

Tap the heart to make a recipe your favorite. Each person has their own, and the names show on the recipe. Claude
[plans one or two favorites](planning.md#start-a-week) into each new week. After a dinner you can also [say how it was](planning.md#say-how-it-was):
**Again: Alex** and **Not again: Robin** are on the recipe too.

If recipes are missing their cooking times, or the app hasn't looked for their nutrition yet, **Fill In Missing Details** looks for
both on the recipes' own web pages.
A recipe with its whole time saved as preparation gets both times, if its page says how long each takes.

### Tags

<img src="images/recipes-tag.jpg" width="260" alt="Recipes with the tag easy: the filter All Tags now says easy, and only the recipes with that tag are there">

Tags are your own labels, such as "kid-friendly" or "freezer". Type them when you [change a recipe](#change-or-delete-a-recipe), with commas
between them. [Claude Desktop](claude-desktop.md) can add some too when it saves a recipe. **All Tags** lists every tag in your recipes. It is
there once a recipe has one.

Capital letters make no difference: "Kid-Friendly" and "kid-friendly" are the same tag. On a recipe, tap a tag to see all the others with it.

## Add a recipe

<img src="images/add-recipe.jpg" width="260" alt="Add a Recipe: a field for the recipe's link, Get Recipe, and Type It In Myself"> <img src="images/recipe-form.jpg" width="260" alt="The form, filled in from a web page, with the recipe's picture, name, protein, times and servings"> <img src="images/recipe-form-ingredients.jpg" width="260" alt="The form's ingredients, each with an amount, a name and a category">

Tap **+** on **Recipes**.

**From a web page.** Paste the page's address and tap **Get Recipe**. The form opens, filled in with the page's name, picture,
times, servings, nutrition, ingredients and steps. Check it, change what you like, and tap **Save Recipe**. Nothing is saved before that.

- If you already saved that page, the app says under which name. **Open It**, or **Add Another Copy**.
- If the page has no recipe data, or its site doesn't let the app read it, the app says so. Tap **Type It In** for an empty
  form. The link is kept with the recipe. Some of the largest recipe sites refuse to be read this way.
- Only public web pages can be read. Addresses inside your own network are refused.

**From a card or your head.** Tap **Type It In Myself** (`/recipes/new`). Only the name is required.

- **Automatic** picks the protein and an ingredient's category from the names. The recipe's own name counts first, so pork chops
  with chicken stock are pork. The category is the heading the ingredient is listed under in the recipe.
- Earlier versions saved some proteins wrong, such as pork for hamburgers, or chicken for planned pork chops with chicken stock.
  They are corrected once, when this version starts for the first time. Where you had picked another protein yourself, yours stays.
- In recipes that Claude planned, most ingredients used to be under **Other**. They are sorted when this version starts. A recipe you
  typed in or changed yourself stays as it is.
- Enter after an ingredient's name starts the next ingredient.
- A recipe without a picture shows a food symbol that fits its name, or [a photo of your own](#use-your-own-photo).

You can also ask [Claude Desktop](claude-desktop.md) to save a recipe. When you [enter your own plan](planning.md#enter-your-own-plan), the
recipes you link to or paste are saved with the week.

## Nutrition per serving

<img src="images/nutrition.jpg" width="260" alt="A recipe with a box called Per Serving: calories, carbs, fiber, protein and fat, above its ingredients">

Many recipe pages say what one serving has: calories, carbs, fiber, protein and fat. The app reads them along with the recipe and
shows them above the ingredients. They are also on the printed recipe and in its PDF, and **Recipes** shows the carbs.

- **The app never guesses.** When a page says nothing, nothing is shown. The same goes for numbers for 100 grams, or ones too high
  for one serving.
- **They are the page's numbers.** The app doesn't check them, and they don't change when you change the ingredients. You can
  correct or clear them, or type in your own, in the recipe's form under **Nutrition per Serving**.
- **Carbs mean what the page means by them.** Most pages count the fiber in, as a food label in the United States does. Some
  low-carb sites, such as Diet Doctor, give net carbs, without the fiber. Their data doesn't say so, so the app can't either. If
  every gram matters to you, open the recipe's page.
- **They are for one serving,** also when you cook half or double the amounts.
- **Some sites send programs an empty page.** Then the app finds nothing there, though you see the numbers in your browser.
- **For recipes you already have,** tap **Fill In Missing Details** on **Recipes**. Recipes in a new plan get theirs by themselves.
  What you typed in stays, and what you cleared stays away.
- **This Week adds them up** for each day. See [carbs and calories for the week](planning.md#carbs-and-calories).

## Use your own photo

<img src="images/own-photo.jpg" width="260" alt="A recipe's form with an own photo at the top, and Change Photo and Remove Photo below it"> <img src="images/own-photo-recipe.jpg" width="260" alt="The recipe with the own photo as its picture">

When you add or change a recipe, tap **Add a Photo** at the top of the form. If the recipe has a picture from its web page, the
button says **Use Your Own Photo**. Take a photo, or choose one that you have. On a computer you can also drop it there. Then tap
**Save Recipe**.

Your photo shows wherever the recipe does, also on the [kitchen display](kitchen-display.md). **Remove Photo** brings back the
picture from the web page, if there was one. [Claude](claude-desktop.md#a-photo-for-a-recipe) can add a photo from a file too.

- **Where and when you took it isn't kept.** Phones often save that inside a photo. The app makes a smaller copy before it sends
  the photo, and leaves it out.
- **It is saved with the recipe,** in the app's own database, so it is in every [backup](backups.md) too.
- **Its address can't be guessed.** Anyone who has the address of the photo can open it without signing in, because kitchen
  screens have to. The address stops working when you change or remove the photo.

## Change or delete a recipe

<img src="images/recipe-notes.jpg" width="260" alt="The end of a recipe: notes, two tags, and the link to the original page"> <img src="images/delete-recipe.jpg" width="260" alt="Deleting a recipe that is planned lists the day it is planned for">

Open the recipe and tap the pencil at the top (`/recipes/edit`). The change shows wherever the recipe is used, in past weeks
too. The [grocery lists](groceries.md) change with it, except for weeks that are over.

**Notes** are for what the page didn't say, and [tags](#tags) are your own labels. Both are shown below the ingredients.

**Delete Recipe** is at the bottom of the form. It asks first, and it can't be undone. If plans use the recipe, the question
lists those meals, and **Delete Recipe and 2 Meals** takes them off the plans as well. **Keep Recipe** changes nothing. To
keep a day planned, [swap in another recipe](planning.md#adjust-it) first.

## Cook it

<img src="images/recipe.jpg" width="260" alt="A recipe with its picture, total time and two large buttons"> <img src="images/ingredients.jpg" width="260" alt="Ingredients with amounts doubled"> <img src="images/cooking-step.jpg" width="260" alt="One cooking step in large type, with Back and Next">

Open a recipe (`/cook/…`) and:

1. Check **Ingredients**. **½×**, **1×** and **2×** change the amounts and the number of servings on this screen. They do not change the grocery list or
   amounts written inside the steps. While you cook, the top of each step reminds you.
2. Tap **Start Cooking** to see one step at a time in large type. **Next** and **Back** move between steps.

### Cook a planned meal

<img src="images/planned-amounts.jpg" width="260" alt="Ingredients of a planned dinner at 1½×, for Monday dinner with 2 people and Tuesday lunch with 1 person">

Open the meal from **This Week**, not from **Recipes**. Then the amounts are already right for who is home and for the
leftovers you planned, and a line above them says for which meals. The [grocery list](groceries.md#how-much-is-bought) buys the
same amounts. Leftovers say which dinner they are from.

### Timers

<img src="images/timers.jpg" width="260" alt="Cook on low 6 hours, with a button to start a 6 hour timer. Below it, a 12 minute timer for a step of another recipe counts down">

A step that names a time, such as "roast 25-30 minutes", has a button to start a timer for it. A step with minutes of its own, from
the recipe's form, has one for those. For "25-30 minutes" the timer takes 25, when it is time to look.

Start as many as you need. They go on while you read other steps, the ingredients or another recipe, and are right again when you
come back to the page later. When one is over, it rings for a minute, or until you tap its cross.

**A timer rings only while a recipe is open and the screen is on.** A phone that locked itself or shows another app stays silent, and
so does a muted one. At a [secure address](../remote-access.md) (https) the app keeps the screen on for the last hour of a timer. At
home, at an address with http, browsers don't allow that, so set the phone to stay on while you cook, or use your oven's timer for
what must not burn. For timers and hands-free cooking on a screen in the kitchen, there is the [kitchen display](kitchen-display.md).

**View Original Recipe** opens the page the recipe came from.

### What you cooked

<img src="images/cooked-days.jpg" width="260" alt="The days a recipe was cooked, each with a button to remove it, and a date with We Cooked It below them">

Below its ingredients, each recipe lists the days you cooked it. You don't have to do anything for that: a planned meal counts
once its day is over. Leftovers don't count again.

If it went differently, correct it there:

- **You ate something else.** Tap the **×** next to that day.
- **You cooked it without planning it.** Choose the day and tap **We Cooked It**.

This changes only the history. The plan of that week stays as it was. If you change or delete that plan later, the days that you
added or removed stay as you left them.

## Pair a drink

<img src="images/pair-a-drink.jpg" width="260" alt="Pair a Drink: who the drinks are for, the best match, and the drinks the home bar has everything for"> <img src="images/one-or-two-away.jpg" width="260" alt="One or Two Away: a Negroni and a drink without alcohol, each with what you have, the one thing you need and Add to the Grocery List below it, and the button Suggest Others"> <img src="images/to-drink.jpg" width="260" alt="To Drink below a recipe, with the Negroni that was added and the button Pair a Drink">

Below a recipe's ingredients, under **To Drink**, tap **Pair a Drink**. Claude suggests wine, beer, cocktails and drinks without
alcohol for that dish, in three groups:

| Group | What is in it |
| --- | --- |
| **The Best Match** | What goes best with the dish, whatever you have at home |
| **From Your Bar** | What you can pour or mix right now, from your [home bar](household.md#home-bar) |
| **One or Two Away** | What takes one or two things you don't have. The drinks you have the most for come first |

Each drink says why it fits, and a mixed one how to make it. **You have** and **You need** list what it takes. A wine or a beer
says **In your bar** or **Not in your bar**.

- **Add to the Recipe** keeps a drink under **To Drink**, for everyone in your household. A recipe keeps up to 12. The **×** next
  to a drink takes it off again. The drinks you keep are also on the [printed recipe](#print-or-save-it), on the
  [printed week](planning.md#print-it) and on the [kitchen display](kitchen-display.md#cook-from-it).
- **Add to the Grocery List**, under **You need**, puts what the drink still takes on a grocery list. See
  [below](#buy-what-a-drink-still-takes).
- **Suggest Others** asks for drinks you haven't seen yet.

**The app checks what you have, not Claude.** Something counts only when your home bar lists it. Where one thing stands in for
another, the drink names the bottle, such as "Gin (your London Dry Gin)".

**Who the drinks are for** is in the first line. Open the meal from **This Week**, and it is everyone who is home that day. For a
dinner, the [guests](household.md#guests) of that evening are there too. Opened from **Recipes**, it is your whole household.
Their [**Drink Notes**](household.md#family-members) count, and so does who is 21:

- If nobody at the table has **21+** ticked, you get drinks without alcohol only, and the page says so.
- If some have it and some don't, at least one drink without alcohol is among the suggestions.

Each time you open **Pair a Drink** or tap **Suggest Others**, Claude is asked once, which counts toward your Claude plan. If you
close the sheet before it answers, the question is taken back.

The drinks are well-known ones, from what Claude knows. Unlike your recipes, they don't come from a web page. If Claude can't
answer, the page says so, and **Try Again** asks once more.

### Buy what a drink still takes

A drink that is missing something has **Add to the Grocery List** under **You need**. One tap puts everything it still takes on
a list, and the drink then says which one:

| You opened the recipe from | Where it goes |
| --- | --- |
| A meal of this week or a later one | That week's list, at once, like a [last-minute item](groceries.md#add-something-else). The drink says **On the grocery list for** that week |
| **Recipes**, or a week that is over | **On your next grocery list**: the next list you open has it, marked **For a drink**. Like an item [from a shortcut](groceries.md#by-voice-or-camera), it stays on your lists until you check it off |

What is on the list already is not there twice. If you had checked it off as something you have, it goes back to being something
to buy, because your home bar says you don't have it. A bottle or a mixer is listed under **Beverages** when the app knows its
name. [Move](groceries.md#move-an-item) one that it didn't know.

Buying something does not add it to your [home bar](household.md#home-bar). Add it there when it is at home, so that the next
suggestions count it.

## Print or save it

The buttons at the top of a recipe print the whole recipe (`/print/recipe`) or download it as a PDF. Both end with **To Drink**:
the drinks you [kept with the recipe](#pair-a-drink), each with why it fits, what goes into it and how to mix it.
