# Planning a week

**This Week** (`/`) shows one week at a time. Use the arrows for any other week.

## Start a week

<img src="images/no-plan.jpg" width="260" alt="A week with no plan, offering Plan This Week for Me, Pick Meals Myself and Repeat an Earlier Week"> <img src="images/pick-meals.jpg" width="260" alt="Picking meals: days across the top, recipes below, and the chosen meals in a panel">

**Plan This Week for Me** asks Claude for the whole week. Add anything it should know this time, such as guests on
Saturday. What is left in the fridge or freezer goes under [**Use Up First**](#use-up-whats-left). It works from your [household's preferences](household.md): diet, dislikes, appliances,
who is away, which [evenings are busy](household.md#busy-evenings), the sales ad, and whether to plan lunches and breakfasts. Every meal comes from a real recipe page, which
also gives the preparation and cooking times. The link is kept with the recipe.

This takes a few minutes. A panel shows what Claude is doing. You can close it, leave the page or reload, and the work
goes on. With [notifications](household.md#notifications) on, your phone tells you when it is done. One plan at a time can be made
for a household.

If planning doesn't work, the app says so to whoever asked for it, even if they only come back later that day. Just try
again. If it keeps happening, tell the person who runs Palm & Pine for you: [the reason is in the dashboard](aspire-tour.md#why-was-that-slow).

**Pick Meals Myself** (`/pick`) uses recipes you already have:

1. Choose a day, and **Breakfast**, **Lunch** or **Dinner**.
2. Tap a recipe. For dinners, the next day is selected for you.
3. Tap **Create Plan**.

Filter by protein, total time, or a family member's favorites.

### Repeat a week

<img src="images/repeat-week.jpg" width="260" alt="Repeat an Earlier Week: each earlier week with its dates and dinners">

**Repeat an Earlier Week** plans an empty week like one you had before, without AI. Tap the week you want, and its meals go on
the same days. The [grocery list](groceries.md#how-much-is-bought) buys for the people who are home this time. The days you
ate out then stay empty, and that week's last-minute items don't come along.

It doesn't look at your calendar. If an evening is busy now, swap that dinner.

### Use up what's left

<img src="images/use-up.jpg" width="260" alt="Use Up First: half a cucumber with the day and meal that uses it, and a bag of spinach that isn't planned yet"> <img src="images/groceries-at-home.jpg" width="260" alt="Groceries: under the cucumber it says You have half at home">

Under **Use Up First**, at the end of **This Week**, write what should be eaten before you buy more, and how much there is if you
like. The list belongs to the household and stays until the food is used:

- **The next plan starts with it,** on the earliest days it fits. That also goes for a tweak and for a plan made with
  [Claude Desktop](claude-desktop.md). It isn't given to a second week.
- **Each item says which meal uses it,** or **Not planned yet**. Meals you pick, swap or repeat count too.
- **It leaves the list by itself** once the day of that meal is over. If you
  [didn't cook it after all](recipes.md#what-you-cooked), the food is back. Is something left over? Add it again. Tap the cross when it was eaten
  some other way.
- **The grocery list says what you have:** "You have half at home". The item stays on the list, because only you can tell
  whether that is enough. If it is, [check it off](groceries.md#check-off-and-order).

The app goes by the name. "Chicken thighs" is found in a recipe with "boneless skinless chicken thighs", but "Milk" isn't
found in "coconut milk". If a meal uses something and the list doesn't notice, remove the item yourself.

### Plan without Claude

A model on the computer that runs the app can plan instead, so nothing about your household leaves it. Install
[Ollama](https://ollama.com/), get a model, and start the app with `PLANNER=ollama`:

```bash
ollama pull qwen3:14b
PLANNER=ollama aspire run --apphost src/MealPlanner.AppHost
```

This is for everyone who uses this copy of the app. What is different:

- **The recipes are made up,** not from a web page, and have no photo until you [add your own](recipes.md#use-your-own-photo).
  Each one says so under **Notes**. Check its ingredients and instructions before you cook it, above all when somebody has an
  allergy.
- **The sales ad is not used.** The model can't open links.
- **It can take up to 9 minutes.** If it needs longer, planning fails. Try again with dinners only.

`OLLAMA_MODEL` chooses another model.

## Adjust it

<img src="images/this-week.jpg" width="260" alt="This Week with a card per day and Mark as Dining Out under each">

- **Change something in your own words.** Under **Tweak This Plan**, write "Swap Tuesday for chicken". Claude changes only
  that, and the conversation stays with the plan.
- **Eating out?** Tap **Mark as Dining Out** on the day. Its meals are removed, and **Plan This Day Instead** opens the
  day again, without the old meals.
- **Start over.** **Re-plan This Week from Scratch** asks Claude for a new plan and keeps the week's
  [last-minute items](groceries.md#add-something-else). **Delete Week & Start Over** leaves the week empty, also when it
  was planned more than once. Either way, recipes stay in your library.

The [grocery list](groceries.md) follows every change by itself.

## Review it with the family

<img src="images/meals.jpg" width="260" alt="Meals: each day with who is home and a Swap button per meal"> <img src="images/swap-meal.jpg" width="260" alt="Choosing a replacement recipe for a meal">

**Meals** (`/review`) lists the plan for the latest week you have planned, with who is away each day. **Swap** replaces one meal with another recipe
from your library, without AI.

A new plan is a draft. **Send to Household for Review** marks it as in review, and after 24 hours it becomes final. Everyone
else in the household who turned on [notifications](household.md#notifications) hears about it on their phone.

## Print it

The printer button opens a clean page to print (`/print/plan`), and the button next to it downloads a PDF. From **Meals**,
the PDF is a menu that also shows who is away.
