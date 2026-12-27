import { useEffect, useState } from 'react'
import { api, type FoodWarning, type FoodWarnings } from './api'

const NONE: FoodWarning[] = []

/** Who at a meal can't eat something in a recipe, or doesn't like it. */
export const warningsFor = (all: FoodWarnings | undefined, recipeId: string, date: string, slot: string): FoodWarning[] => {
  const day = all?.days.find((d) => d.date === date)
  return (day && all?.tables[slot === 'Dinner' ? day.dinner : day.meals]?.[recipeId]) ?? NONE
}

/** The same, for choosing among recipes. They are for all of these days at once, so another day never shows the wrong people. */
export function useFoodWarnings(from: string, to = from) {
  const [all, setAll] = useState<FoodWarnings>()
  const [unchecked, setUnchecked] = useState(false)
  useEffect(() => {
    let left = false
    api.foodWarnings(from, to).then((now) => { if (!left) { setAll(now); setUnchecked(false) } }).catch(() => { if (!left) setUnchecked(true) })
    return () => { left = true }
  }, [from, to])
  return { unchecked, notFor: (recipeId: string, date: string, slot: string) => warningsFor(all, recipeId, date, slot) }
}

/** "shrimp, crab and 2 more" */
export const inShort = (foods: string[]) => (foods.length <= 3 ? foods.join(', ') : `${foods.slice(0, 2).join(', ')} and ${foods.length - 2} more`)
