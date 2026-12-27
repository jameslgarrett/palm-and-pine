import { useEffect, useState } from 'react'
import { api, type MealDays, type Plan, type PlanEntry } from './api'
import { dayLabel, dayName } from './dates'
import { FoodImage } from './foodImage'
import { Icon } from './Icon'
import { RecipePickerModal } from './RecipePickerModal'
import { bySlot, SLOTS, type Slot } from './slots'
import { fmtMins, totalMins } from './time'
import { Group, Sheet } from './ui'

const FAILED = 'That didn’t work. Close this and try again.'
type Step = { to: 'move' | 'swap' | 'remove'; meal: PlanEntry } | { to: 'add'; slot: Slot }

/** Changes the meals of one day by hand: move, swap, remove or add one. `onDone` after every change, which also closes it. */
export function ChangeDay({ plan, date, onDone, onClose }: { plan: Plan; date: string; onDone: () => void; onClose: () => void }) {
  const meals = plan.entries.filter((e) => e.date === date).sort(bySlot)
  const free = SLOTS.filter((s) => !meals.some((m) => m.slot === s))
  const [step, setStep] = useState<Step | null>(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')

  async function change(what: () => Promise<unknown>) {
    setBusy(true); setError('')
    try { await what(); onDone() }
    catch { setError(FAILED); setStep(null); setBusy(false) }
  }

  if (step?.to === 'move')
    return <MoveMeal plan={plan} meal={step.meal} busy={busy} onMove={(to) => change(() => api.moveMeal(plan.id, step.meal.id, to))} onClose={() => setStep(null)} />
  if (step?.to === 'remove')
    return <RemoveMeal plan={plan} meal={step.meal} busy={busy} onRemove={() => change(() => api.removeMeal(plan.id, step.meal.id))} onClose={() => setStep(null)} />
  if (step?.to === 'swap')
    return <RecipePickerModal title={`Swap ${step.meal.slot.toLowerCase()} — replacing ${step.meal.recipe?.name ?? 'this meal'}`} meal={step.meal}
      onPick={(id) => change(() => api.swapEntry(plan.id, step.meal.id, id))} onClose={() => setStep(null)} />
  if (step?.to === 'add') {
    const add = (recipeId: string, isLeftover: boolean) => change(() => api.addMeal(plan.id, { date, slot: step.slot, recipeId, isLeftover }))
    return (
      <RecipePickerModal title={`Add ${step.slot} on ${dayName(date)}`} meal={{ date, slot: step.slot }} onPick={(id) => add(id, false)} onClose={() => setStep(null)}
        first={<Leftovers meals={cookedBefore(plan, date, step.slot)} onPick={(m) => add(m.recipeId, true)} />} />
    )
  }

  return (
    <Sheet title={dayLabel(date)} onClose={onClose}>
      <div className="space-y-5 overflow-y-auto px-4 pb-6">
        {error && <p role="alert" className="px-1 text-subhead text-red">{error}</p>}
        {meals.map((m) => {
          const which = `${m.slot.toLowerCase()}, ${m.recipe?.name ?? 'meal'}`
          return (
            <Group key={m.id} title={m.slot}>
              <div className="flex items-center gap-3 px-4 py-2.5">
                <FoodImage recipe={m.recipe} className="size-14 shrink-0 rounded-xl" emojiClass="text-3xl" />
                <div className="min-w-0 flex-1">
                  <div className="font-medium">{m.recipe?.name}</div>
                  <div className="text-footnote text-secondary">{m.isLeftover ? 'Leftovers' : m.recipe && totalMins(m.recipe) > 0 && fmtMins(totalMins(m.recipe))}</div>
                </div>
              </div>
              <div className="grid grid-cols-3 divide-x divide-line text-subhead">
                <button type="button" onClick={() => setStep({ to: 'move', meal: m })} disabled={busy} aria-label={`Move ${which}`} className="min-h-12 text-tint disabled:opacity-40">Move</button>
                <button type="button" onClick={() => setStep({ to: 'swap', meal: m })} disabled={busy} aria-label={`Swap ${which}`} className="min-h-12 text-tint disabled:opacity-40">Swap</button>
                <button type="button" onClick={() => setStep({ to: 'remove', meal: m })} disabled={busy} aria-label={`Remove ${which}`} className="min-h-12 text-red disabled:opacity-40">Remove</button>
              </div>
            </Group>
          )
        })}
        {free.length > 0 && (
          <Group title="Add a Meal">
            {free.map((slot) => (
              <button key={slot} type="button" onClick={() => setStep({ to: 'add', slot })} disabled={busy}
                className="flex min-h-12 w-full items-center gap-2 px-4 text-left text-tint disabled:opacity-40">
                <Icon name="plus" className="size-4" />{slot}
              </button>
            ))}
          </Group>
        )}
      </div>
    </Sheet>
  )
}

/** Every day the meal can go to, with what that does to the rest of the week. */
function MoveMeal({ plan, meal, busy, onMove, onClose }: { plan: Plan; meal: PlanEntry; busy: boolean; onMove: (to: string) => void; onClose: () => void }) {
  const [options, setOptions] = useState<MealDays>()
  const [error, setError] = useState('')
  useEffect(() => { api.mealDays(plan.id, meal.id).then(setOptions).catch(() => setError(FAILED)) }, [plan.id, meal.id])

  return (
    <Sheet title={`Move ${meal.recipe?.name ?? 'This Meal'}`} onClose={onClose} closeLabel="Back">
      <div className="space-y-3 overflow-y-auto px-4 pb-6">
        <p className="px-1 text-subhead text-secondary">
          It is {dayName(meal.date)}’s {meal.slot.toLowerCase()}{meal.isLeftover ? ', from leftovers. They can’t go before the meal they are left over from' : ''}. The grocery list follows.
        </p>
        {error && <p role="alert" className="px-1 text-subhead text-red">{error}</p>}
        {!options && !error && <p className="px-1 text-secondary">Loading…</p>}
        <ul className="card divide-y divide-line overflow-hidden">
          {options?.days.map((d) => (
            <li key={d.date}>
              <button type="button" onClick={() => onMove(d.date)} disabled={busy} className="flex min-h-13 w-full items-center gap-3 px-4 py-2.5 text-left disabled:opacity-40">
                <span className="min-w-0 flex-1">
                  <span className="block font-medium">{dayLabel(d.date)}</span>
                  <span className="block text-footnote text-secondary">
                    {d.trades.length > 0 ? `Trades places with ${d.trades.map((t) => t.recipe).join(' and ')}` : d.diningOut ? 'Dining out until now' : 'Free'}
                  </span>
                  {d.follow.map((f) => (
                    <span key={f.date + f.slot} className="block text-footnote text-secondary">{dayName(f.date)}’s {f.slot.toLowerCase()} is leftovers, and goes along to {dayName(f.to)}</span>
                  ))}
                  {d.lost.map((l) => (
                    <span key={l.date + l.slot} className="block text-footnote text-orange">{dayName(l.date)}’s {l.slot.toLowerCase()} is leftovers, and comes off the plan</span>
                  ))}
                </span>
                <Icon name="right" className="size-4 shrink-0 text-secondary" />
              </button>
            </li>
          ))}
        </ul>
      </div>
    </Sheet>
  )
}

function RemoveMeal({ plan, meal, busy, onRemove, onClose }: { plan: Plan; meal: PlanEntry; busy: boolean; onRemove: () => void; onClose: () => void }) {
  const [options, setOptions] = useState<MealDays>()
  const [error, setError] = useState('')
  useEffect(() => { api.mealDays(plan.id, meal.id).then(setOptions).catch(() => setError(FAILED)) }, [plan.id, meal.id])
  const also = options?.leftovers.map((l) => `${dayName(l.date)}’s ${l.slot.toLowerCase()}`) ?? []

  return (
    <Sheet title={`Remove ${meal.recipe?.name ?? 'This Meal'}?`} onClose={onClose} closeLabel="Back">
      <div className="space-y-4 overflow-y-auto px-4 pb-6">
        {error
          ? <p role="alert" className="px-1 text-red">{error}</p>
          : <p className="px-1">
              {!options ? 'Loading…' : <>It comes off the plan, and what only it needs comes off the grocery list. The recipe stays in your recipes.</>}
            </p>}
        {also.length > 0 && <p className="px-1 text-orange">{also.join(' and ')} would be its leftovers, so {also.length === 1 ? 'that comes' : 'those come'} off too.</p>}
        <div className="space-y-2">
          <button type="button" onClick={onRemove} disabled={busy || !options} className="btn min-h-13 w-full bg-fill text-red">Remove {also.length > 0 ? `${also.length + 1} Meals` : 'Meal'}</button>
          <button type="button" onClick={onClose} className="btn min-h-13 w-full bg-tint-fill text-white">Keep {also.length > 0 ? 'Them' : 'It'}</button>
        </div>
      </div>
    </Sheet>
  )
}

/** What is cooked earlier in the week, the latest first. Eating it again makes the cook make more of it. */
function cookedBefore(plan: Plan, date: string, slot: Slot) {
  const before = plan.entries.filter((e) => !e.isLeftover && (e.date < date || (e.date === date && bySlot(e, { slot }) < 0)))
    .sort((a, b) => b.date.localeCompare(a.date) || bySlot(b, a))
  return before.filter((e, i) => before.findIndex((x) => x.recipeId === e.recipeId) === i)
}

function Leftovers({ meals, onPick }: { meals: PlanEntry[]; onPick: (m: PlanEntry) => void }) {
  if (meals.length === 0) return null
  return (
    <Group title="Leftovers of" footer="You cook that much more of it the first time.">
      {meals.map((m) => (
        <button key={m.id} type="button" onClick={() => onPick(m)} className="flex min-h-12 w-full items-center gap-3 px-4 py-2 text-left">
          <span className="min-w-0 flex-1">
            <span className="block text-subhead font-medium">{m.recipe?.name}</span>
            <span className="block text-footnote text-secondary">{dayName(m.date)}’s {m.slot.toLowerCase()}</span>
          </span>
          <Icon name="plus" className="size-4 shrink-0 text-tint" />
        </button>
      ))}
    </Group>
  )
}
