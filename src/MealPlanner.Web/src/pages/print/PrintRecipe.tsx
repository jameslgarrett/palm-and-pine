import { useEffect, useState } from 'react'
import { useParams } from 'react-router'
import { api, type DrinkPairing, type Recipe } from '../../api'
import { useAutoPrint } from './printUtils'
import { RecipeBody } from './RecipeBody'

// Single recipe, full ingredients + steps. Opened in a new window and auto-printed.
export default function PrintRecipe() {
  const { id } = useParams()
  const [r, setR] = useState<Recipe | null>(null)
  const [drinks, setDrinks] = useState<DrinkPairing[] | null>(null)   // null: not known yet, and the page waits for them
  const [error, setError] = useState('')

  useEffect(() => {
    if (!id) return
    let cancelled = false
    api.recipe(id)
      .then((rec) => !cancelled && setR(rec))
      .catch(() => !cancelled && setError('Could not load this recipe. Check your connection and that you are signed in, and reload this page.'))
    api.pairings(id).catch(() => []).then((kept) => !cancelled && setDrinks(kept))   // the recipe prints without them too
    return () => { cancelled = true }
  }, [id])

  useAutoPrint(!!r && !!drinks && !error)

  if (error) return <div data-paper className="p-8 text-stone-600">{error}</div>
  if (!r) return <div data-paper className="p-8 text-stone-400">Preparing print view…</div>

  return (
    <div data-paper className="mx-auto max-w-3xl p-8 text-stone-900 print:p-0">
      <RecipeBody r={r} drinks={drinks ?? []} />
    </div>
  )
}
