import { useCallback, useEffect, useState } from 'react'
import { api, type RecipeFilters, type RecipeSummary } from './api'
import { useAnswer } from './useAnswer'

/**
 * The recipes that fit a search, and the proteins and tags to choose from. `found` is missing until there is an answer. When none comes,
 * `unreachable` says so, because then nobody knows whether a recipe fits. `tries` counts how often `again` was asked for.
 */
export function useRecipeSearch(search: RecipeFilters) {
  const [answer, setAnswer] = useState<{ found?: RecipeSummary[]; unreachable?: boolean }>({})
  const [proteins, setProteins] = useState<string[]>([])
  const [tags, setTags] = useState<string[]>([])
  const [tries, setTries] = useState(0)
  const wanted = JSON.stringify(search)

  useEffect(() => {
    let ignore = false   // set when the search changes, so that a late answer doesn't replace the new one's
    const t = setTimeout(() => {
      api.recipes(JSON.parse(wanted)).then((found) => ({ found }), () => ({ unreachable: true })).then((a) => { if (!ignore) setAnswer(a) })
    }, 200)
    return () => { ignore = true; clearTimeout(t) }
  }, [wanted, tries])
  useEffect(() => {
    api.recipeProteins().then(setProteins).catch(() => {})
    api.recipeTags().then(setTags).catch(() => {})
  }, [tries])

  /** Recipes that are on screen stay there until the new answer comes. */
  const again = useCallback(() => { setAnswer((a) => (a.unreachable ? {} : a)); setTries((n) => n + 1) }, [])
  return { ...answer, proteins, tags, tries, again }
}

const NONE: ReadonlySet<string> = new Set()

/** The recipes with this person's heart. While that is `unknown`, an empty heart would be a guess, and tapping it could take one away. */
export function useMyFavorites(tries: number) {
  const [favorites, show] = useAnswer(NONE)
  const [unknown, setUnknown] = useState(false)
  const load = useCallback(() => show(api.myFavorites().then((ids) => new Set(ids))).then(() => setUnknown(false), () => setUnknown(true)), [show])
  useEffect(() => { load() }, [load, tries])
  return { favorites, unknown, load }
}
