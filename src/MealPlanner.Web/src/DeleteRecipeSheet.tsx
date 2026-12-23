import { useEffect, useState } from 'react'
import { api, type RecipeMeal } from './api'
import { dayLabel, iso } from './dates'
import { Sheet } from './ui'

/** Asks before deleting, and names every meal that would go with the recipe. */
export function DeleteRecipeSheet({ id, name, onDeleted, onClose }: { id: string; name: string; onDeleted: () => void; onClose: () => void }) {
  const [meals, setMeals] = useState<RecipeMeal[] | null>(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')

  useEffect(() => {
    api.recipeMeals(id).then(setMeals).catch(() => setError('Could not check which plans use this recipe. Please try again.'))
  }, [id])

  async function remove() {
    if (!meals) return
    setBusy(true); setError('')
    try { await api.deleteRecipe(id, meals.length > 0); onDeleted() }
    catch { setError('The recipe was not deleted. Please try again.'); setBusy(false) }
  }

  const today = iso(new Date())
  const planned = meals?.filter((m) => m.date >= today) ?? []
  const past = meals?.filter((m) => m.date < today) ?? []
  const count = meals?.length ?? 0

  return (
    <Sheet title={`Delete ${name}?`} onClose={onClose}>
      <div className="space-y-4 overflow-y-auto px-4 pb-6">
        {count > 0 ? (
          <>
            <p className="px-1">Your plans use this recipe. Deleting it also takes {count === 1 ? 'this meal' : `these ${count} meals`} off them:</p>
            <Meals title="Planned" meals={planned} />
            <Meals title="Past Meals" meals={past} />
            <p className="px-1 text-subhead text-secondary">
              {planned.length > 0 && `To keep ${planned.length === 1 ? 'that day' : 'those days'}, swap in another recipe on Meals first. `}
              Grocery lists already made stay as they are until you refresh them.
            </p>
          </>
        ) : meals && <p className="px-1">No plan uses this recipe. Deleting it can’t be undone.</p>}
        {!meals && !error && <p className="px-1 text-secondary">Checking your plans…</p>}
        {error && <p role="alert" className="px-1 text-red">{error}</p>}

        <div className="space-y-2">
          <button type="button" onClick={remove} disabled={busy || !meals} className="btn min-h-13 w-full bg-fill text-red">
            {count > 0 ? `Delete Recipe and ${count} Meal${count === 1 ? '' : 's'}` : 'Delete Recipe'}
          </button>
          <button type="button" onClick={onClose} className="btn min-h-13 w-full bg-tint-fill text-white">Keep Recipe</button>
        </div>
      </div>
    </Sheet>
  )
}

function Meals({ title, meals }: { title: string; meals: RecipeMeal[] }) {
  if (meals.length === 0) return null
  return (
    <section className="space-y-2">
      <h3 className="px-4 text-subhead font-semibold text-secondary">{title}</h3>
      <ul className="card divide-y divide-line overflow-hidden">
        {meals.map((m, i) => (
          <li key={i} className="flex min-h-11 items-center justify-between gap-4 px-4 py-2">
            <span>{dayLabel(m.date)}{m.date.slice(0, 4) !== String(new Date().getFullYear()) && `, ${m.date.slice(0, 4)}`}</span>
            <span className="text-secondary">{m.slot}{m.isLeftover && ' (leftovers)'}</span>
          </li>
        ))}
      </ul>
    </section>
  )
}
