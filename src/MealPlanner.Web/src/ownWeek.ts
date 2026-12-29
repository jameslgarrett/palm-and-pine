import type { MealSource, OwnPlan, OwnWeek, Plan, PlanEntry, RecipeInput, SavedRecipe } from './api'
import { dayName } from './dates'
import { bySlot } from './slots'

// The week that somebody planned themselves, while they check and correct it. Nothing here is saved before they agree.

/** `key` stays the same while the meal is changed, so that its leftovers still find it. `Name`: a recipe of only a name. */
export type OwnMeal = {
  key: number; date: string; slot: string; wrote: string; source: MealSource | 'Name'
  recipeId?: string; newRecipe?: number; leftoverOf?: number; link?: string; note?: string
}
export type Draft = { meals: OwnMeal[]; recipes: RecipeInput[]; saved: SavedRecipe[]; diningOut: string[]; bought: boolean }

export function draftOf({ preview, saved }: OwnPlan, old?: Plan): Draft {
  const { meals, recipes, diningOut, groceriesBought } = preview!
  const free = (day: string) => !meals.some((m) => m.date === day)
  return {
    recipes, saved, bought: groceriesBought,
    diningOut: [...new Set([...diningOut, ...(old?.diningOutDates ?? []).filter(free)])],   // a day that was marked before is still one, unless they planned a meal
    meals: meals.map((m, key) => ({
      key, date: m.date, slot: m.slot, wrote: m.wrote, link: m.link ?? undefined, note: m.note ?? undefined,
      recipeId: m.recipeId ?? undefined, newRecipe: m.newRecipe ?? undefined, leftoverOf: m.leftoverOf ?? undefined,
      source: m.recipeId && !saved.some((r) => r.id === m.recipeId) ? 'Choose' : m.source,   // it was deleted since
    })),
  }
}

const isBefore = (a: OwnMeal, b: OwnMeal) => a.date < b.date || (a.date === b.date && bySlot(a, b) < 0)
export const inOrder = (meals: OwnMeal[]) => [...meals].sort((a, b) => a.date.localeCompare(b.date) || bySlot(a, b))

/** The meals that this one can be the leftovers of, the latest first. */
export const cookedBefore = (meals: OwnMeal[], meal: OwnMeal) =>
  inOrder(meals.filter((m) => m.source !== 'Leftovers' && m.source !== 'Choose' && isBefore(m, meal))).reverse()

/** What has to be decided about a meal before the week can be saved, or nothing. */
export function toDecide(meals: OwnMeal[], meal: OwnMeal): string | undefined {
  const same = meals.find((m) => m.key !== meal.key && m.date === meal.date && m.slot === meal.slot)
  if (same) return `There are two meals for ${meal.slot.toLowerCase()} on ${dayName(meal.date)}. Move or remove one.`
  if (meal.source === 'Choose') return 'This meal has no recipe yet.'
  if (meal.source !== 'Leftovers') return undefined
  const of = meals.find((m) => m.key === meal.leftoverOf)
  return of && of.source !== 'Leftovers' && isBefore(of, meal) ? undefined : 'Nothing is cooked before this that it could be the leftovers of.'
}

/** What a meal is called and looks like. Leftovers are the meal they come from. */
export function recipeOf(draft: Draft, meal: OwnMeal): { name: string; photoUrl?: string | null; imageUrl?: string | null; sourceUrl?: string | null } {
  const from = meal.source === 'Leftovers' ? draft.meals.find((m) => m.key === meal.leftoverOf) ?? meal : meal
  return (from.newRecipe !== undefined ? draft.recipes[from.newRecipe] : draft.saved.find((r) => r.id === from.recipeId)) ?? { name: from.wrote || 'No Recipe Yet' }
}

/** A meal of the plan that is there now, to keep. Leftovers can only stay when what they come from does. */
export function kept(draft: Draft, old: PlanEntry, key: number): OwnMeal | undefined {
  const meal: OwnMeal = { key, date: old.date, slot: old.slot, wrote: '', source: 'Saved', recipeId: old.recipeId }
  if (!old.isLeftover) return meal
  const from = cookedBefore(draft.meals, meal).find((m) => m.recipeId === old.recipeId)
  return from && { ...meal, source: 'Leftovers', recipeId: undefined, leftoverOf: from.key }
}

export function agreed(draft: Draft, replaces: string | null): OwnWeek {
  const meals = inOrder(draft.meals)
  return {
    replaces, groceriesBought: draft.bought, diningOut: draft.diningOut, recipes: draft.recipes,
    meals: meals.map((m) => ({
      date: m.date, slot: m.slot,
      ...(m.source === 'Leftovers' ? { leftoverOf: meals.findIndex((x) => x.key === m.leftoverOf) } : m.newRecipe !== undefined ? { newRecipe: m.newRecipe } : { recipeId: m.recipeId }),
    })),
  }
}

export const onlyAName = (name: string, link?: string): RecipeInput => ({
  name, primaryProtein: null, prepMinutes: 0, cookMinutes: 0, servings: null, isLowCarb: false, ingredients: [], steps: [], notes: null, tags: [], sourceUrl: link ?? null, imageUrl: null,
})
