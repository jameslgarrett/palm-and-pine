import { useEffect, useState } from 'react'
import { useParams } from 'react-router'
import { api, type Recipe } from '../../api'
import { useAutoPrint } from './printUtils'
import { RecipeBody } from './RecipeBody'

// Single recipe, full ingredients + steps. Opened in a new window and auto-printed.
export default function PrintRecipe() {
  const { id } = useParams()
  const [r, setR] = useState<Recipe | null>(null)
  const [error, setError] = useState('')

  useEffect(() => {
    if (!id) return
    let cancelled = false
    api.recipe(id)
      .then((rec) => !cancelled && setR(rec))
      .catch(() => !cancelled && setError('Could not load this recipe. Make sure you are signed in.'))
    return () => { cancelled = true }
  }, [id])

  useAutoPrint(!!r && !error)

  if (error) return <div data-paper className="p-8 text-stone-600">{error}</div>
  if (!r) return <div data-paper className="p-8 text-stone-400">Preparing print view…</div>

  return (
    <div data-paper className="mx-auto max-w-3xl p-8 text-stone-900 print:p-0">
      <RecipeBody r={r} />
    </div>
  )
}
