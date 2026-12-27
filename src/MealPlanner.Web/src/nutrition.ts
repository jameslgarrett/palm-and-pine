import type { Nutrition, RecipeSummary, WeekNutrition } from './api'

/** The parts in the order they are shown. The app never works them out: what nobody said is missing. */
export const NUTRITION: { key: keyof Nutrition; label: string; unit: string; max: number }[] = [
  { key: 'calories', label: 'Calories', unit: '', max: 5000 },
  { key: 'carbs', label: 'Carbs', unit: 'g', max: 1000 },
  { key: 'fiber', label: 'Fiber', unit: 'g', max: 1000 },
  { key: 'protein', label: 'Protein', unit: 'g', max: 1000 },
  { key: 'fat', label: 'Fat', unit: 'g', max: 1000 },
]

export const known = (n: Nutrition) => NUTRITION.filter(({ key }) => n[key] != null)

/** "Per serving: 420 calories · 9 g carbs · …", for paper. */
export function nutritionText(n: Nutrition) {
  return `Per serving: ${known(n).map(({ key, label, unit }) => `${n[key]} ${unit && `${unit} `}${label.toLowerCase()}`).join(' · ')}`
}

export const grams = (n: number) => `${n}\u00a0g`

/** " · 12 g carbs", after what else a recipe's line says. Nothing when nobody knows. */
export const carbsToo = (r: RecipeSummary) => (r.nutrition?.carbs != null ? ` · ${grams(r.nutrition.carbs)}\u00a0carbs` : '')

/** Whether to say something about every day of the week. In a week where no recipe says what is in it, that would only be noise. */
export const eachDay = (week: WeekNutrition) => week.carbGoal !== null || week.days.some((d) => d.carbs.total !== null || d.calories.total !== null)
