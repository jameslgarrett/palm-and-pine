# Planning a week

**This Week** (`/`) shows one week at a time. Use the arrows for any other week.

## Start a week

<img src="images/no-plan.jpg" width="260" alt="A week with no plan, offering Plan This Week for Me and Pick Meals Myself"> <img src="images/pick-meals.jpg" width="260" alt="Picking meals: days across the top, recipes below, and the chosen meals in a panel">

**Plan This Week for Me** asks Claude for the whole week. Add anything it should know this time, such as guests on
Saturday or chicken to use up. It works from your [household's preferences](household.md): diet, dislikes, appliances,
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
