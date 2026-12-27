import { useEffect, useState } from 'react'
import { useParams } from 'react-router'
import { api, type DrinkPairing, type Member, type Plan, type PlanEntry, type Recipe } from '../../api'
import { bySlot } from '../../slots'
import { totalMins, fmtMins } from '../../time'
import { ifRefused } from '../../offline'
import { DOW, weekDates, useAutoPrint } from './printUtils'
import { RecipeBody } from './RecipeBody'

// Fridge packet for the week: a one-page cover sheet (what we're eating each day)
// followed by every recipe, each on its own page. Opened in a new window and auto-printed.
export default function PrintPlan() {
  const { id } = useParams()
  const [plan, setPlan] = useState<Plan | null>(null)
  const [members, setMembers] = useState<Member[]>([])
  const [recipes, setRecipes] = useState<Recipe[]>([])
  const [drinks, setDrinks] = useState<Record<string, DrinkPairing[]>>({})   // by recipe: the drinks the household keeps with it
  const [error, setError] = useState('')

  useEffect(() => {
    if (!id) return
    let cancelled = false
    ;(async () => {
      try {
        const p = await api.plan(id)
        if (cancelled) return
        setPlan(p)
        // Each distinct recipe used this week, fetched in full (ingredients + steps).
        const ids = [...new Set(p.entries.map((e) => e.recipeId))]
        const [everyone, full, kept] = await Promise.all([
          api.members(),
          Promise.all(ids.map((rid) => api.recipe(rid).catch(ifRefused))),
          Promise.all(ids.map((rid) => api.pairings(rid).catch(() => []))),   // the week prints without them too
        ])
        if (cancelled) return
        setMembers(everyone)
        setDrinks(Object.fromEntries(ids.map((rid, n) => [rid, kept[n]])))
        setRecipes(full.filter((r) => r !== undefined))
      } catch {
        if (!cancelled) setError('Could not load this plan. Check your connection and that you are signed in, and reload this page.')
      }
    })()
    return () => { cancelled = true }
  }, [id])

  const ready = !!plan && (plan.entries.length === 0 || recipes.length > 0)
  useAutoPrint(ready && !error)

  if (error) return <div data-paper className="p-8 text-stone-600">{error}</div>
  if (!plan) return <div data-paper className="p-8 text-stone-400">Preparing print view…</div>

  const byDate = plan.entries.reduce<Record<string, PlanEntry[]>>((acc, e) => { (acc[e.date] ??= []).push(e); return acc }, {})
  const diningOut = new Set(plan.diningOutDates ?? [])
  const awayOn = (date: string) => members.filter((m) => m.awayDays.includes(date)).map((m) => m.name)

  return (
    <div data-paper className="mx-auto max-w-3xl p-8 text-stone-900 print:p-0">
      {/* ---- Cover sheet (fits one page) ---- */}
      <header className="mb-4">
        <h1 className="text-3xl font-bold">This Week's Meals</h1>
        <div className="text-stone-500">Week of {plan.weekStart}</div>
      </header>

      <div className="divide-y divide-stone-200 border-y border-stone-200">
        {weekDates(plan.weekStart).map((date) => {
          const d = new Date(date + 'T00:00:00')
          const items = (byDate[date] ?? []).slice().sort(bySlot)
          const away = awayOn(date)
          return (
            <div key={date} className="flex gap-4 py-2 break-inside-avoid">
              <div className="w-36 shrink-0">
                <div className="font-semibold">{DOW[d.getDay()]}</div>
                <div className="text-xs text-stone-500">{d.toLocaleDateString(undefined, { month: 'short', day: 'numeric' })}</div>
                {away.length > 0 && <div className="text-xs text-amber-700 mt-0.5">away: {away.join(', ')}</div>}
              </div>
              <div className="flex-1">
                {diningOut.has(date) ? (
                  <div className="text-stone-500">Dining out</div>
                ) : items.length === 0 ? (
                  <div className="text-stone-400">No meal planned</div>
                ) : (
                  items.map((e) => (
                    <div key={e.id}>
                      <span className="text-xs uppercase text-stone-400">{e.slot}: </span>
                      <span className="font-medium">{e.recipe?.name}</span>
                      {e.isLeftover && <span className="ml-1 text-xs text-amber-600">leftovers</span>}
                      {e.slot === 'Dinner' && e.isEasyNight && <span className="ml-1 text-xs text-amber-600">easy</span>}
                      {!e.isLeftover && e.recipe && totalMins(e.recipe) > 0 && (
                        <span className="text-xs text-stone-400"> · {fmtMins(totalMins(e.recipe))}</span>
                      )}
                      {/* Leftovers are another day's meal, so the drinks are with that one. */}
                      {!e.isLeftover && (drinks[e.recipeId]?.length ?? 0) > 0 && (
                        <div className="text-xs text-stone-500">To drink: {drinks[e.recipeId].map((d) => d.name).join(', ')}</div>
                      )}
                    </div>
                  ))
                )}
              </div>
            </div>
          )
        })}
      </div>

      {recipes.length > 0 && (
        <div className="mt-2 text-xs text-stone-400">Recipes follow — one per page.</div>
      )}

      {/* ---- Recipes, each starting on a new page ---- */}
      {recipes.map((r) => (
        <div key={r.id} className="break-before-page pt-2">
          <RecipeBody r={r} drinks={drinks[r.id]} />
        </div>
      ))}
    </div>
  )
}
