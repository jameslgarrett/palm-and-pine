import { useEffect, useState } from 'react'
import { did } from './analytics'
import { api, HttpError, type OwnPlan, type Plan, type RecipeInput, type SavedRecipe } from './api'
import { ChangeOwnMeal } from './ChangeOwnMeal'
import { addDays, dayLabel, dayName, iso, parseIso } from './dates'
import { FoodImage } from './foodImage'
import { hostOf } from './hostOf'
import { Icon } from './Icon'
import { agreed, draftOf, inOrder, kept, recipeOf, toDecide, type Draft, type OwnMeal } from './ownWeek'
import { SLOTS } from './slots'
import { Group, Problem } from './ui'

const FROM: Record<OwnMeal['source'], string> = {
  Choose: 'No Recipe Yet', Saved: 'From Your Recipes', Link: 'From Your Link', Web: 'Found on the Web', Pasted: 'As You Wrote It', Leftovers: 'Leftovers', Name: 'Only a Name',
}

// A phone may drop the page while somebody looks something up, and their corrections would be gone.
const KEPT = 'ownPlan'
function keptDraft(id: string): Draft | undefined {
  try { const { id: of, draft } = JSON.parse(sessionStorage.getItem(KEPT) ?? 'null') ?? {}; return of === id ? draft : undefined } catch { return undefined }
}

/** What was understood of somebody's own plan, day by day, to correct and to agree to. Only its last button changes the week. */
export function CheckOwnPlan({ week, own, old, onOldChanged, onRewrite, onSaved }: {
  week: string; own: OwnPlan; old?: Plan; onOldChanged: () => void; onRewrite: () => void; onSaved: () => void
}) {
  const [draft, setDraft] = useState(() => keptDraft(own.id) ?? draftOf(own, old))
  const [changing, setChanging] = useState<OwnMeal | null>(null)   // a new one is not in the week before it has a recipe
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState('')
  useEffect(() => { sessionStorage.setItem(KEPT, JSON.stringify({ id: own.id, draft })) }, [own.id, draft])

  const { meals, diningOut } = draft
  const days = Array.from({ length: 7 }, (_, i) => iso(addDays(parseIso(week), i)))
  const nextKey = Math.max(-1, ...meals.map((m) => m.key)) + 1
  const open = inOrder(meals).filter((m) => toDecide(meals, m)).map((m) => `${dayName(m.date)}’s ${m.slot.toLowerCase()}`)
  const isIn = (meal: OwnMeal) => meals.some((m) => m.key === meal.key)

  /** Puts a meal in the week, new or changed. A day with a meal is no day to eat out. */
  const put = (meal: OwnMeal, more: Partial<Draft> = {}) => setDraft((d) => ({
    ...d, ...more, diningOut: d.diningOut.filter((day) => day !== meal.date),
    meals: d.meals.some((m) => m.key === meal.key) ? d.meals.map((m) => (m.key === meal.key ? meal : m)) : [...d.meals, meal],
  }))
  function move(meal: OwnMeal, to: { date?: string; slot?: string }) {
    const moved = { ...meal, ...to }
    if (isIn(meal)) put(moved)
    setChanging(moved)
  }
  function choose(meal: OwnMeal, from: Partial<OwnMeal>, added?: { recipe: RecipeInput } | { saved: SavedRecipe }) {
    const { key, date, slot, wrote } = meal
    const recipes = added && 'recipe' in added ? [...draft.recipes, added.recipe] : draft.recipes
    const saved = added && 'saved' in added ? [...draft.saved.filter((r) => r.id !== added.saved.id), added.saved] : draft.saved
    put({ key, date, slot, wrote, source: 'Choose', ...from, newRecipe: recipes === draft.recipes ? undefined : recipes.length - 1 }, { recipes, saved })
    setChanging(null)
  }
  function remove(meal: OwnMeal) { setDraft((d) => ({ ...d, meals: d.meals.filter((m) => m.key !== meal.key) })); setChanging(null) }
  function eatOut(day: string, out: boolean) { setDraft((d) => ({ ...d, diningOut: out ? [...d.diningOut, day] : d.diningOut.filter((x) => x !== day) })) }
  function keep(day: string) {
    const all = (old?.entries ?? []).filter((e) => e.date === day).flatMap((e, i) => kept(draft, e, nextKey + i) ?? [])
    const recipes = (old?.entries ?? []).flatMap((e) => (e.date === day && e.recipe ? [e.recipe] : []))
    setDraft((d) => ({ ...d, meals: [...d.meals, ...all], saved: [...d.saved, ...recipes.filter((r) => !d.saved.some((s) => s.id === r.id))] }))
  }

  async function save() {
    setSaving(true); setError('')
    try {
      await api.saveOwnPlan(week, agreed(draft, old?.id ?? null))
      sessionStorage.removeItem(KEPT)
      did('week planned', 'by hand')
      onSaved()
    } catch (e) {
      const changed = e instanceof HttpError && e.status === 409
      setError(e instanceof HttpError && e.status < 500 ? `${e.message}${changed ? ' Nothing was saved. Look at what comes off the plan now, and try again.' : ''}` : 'The week was not saved, and is as it was. Please try again.')
      if (changed) onOldChanged()
      setSaving(false)
    }
  }

  return (
    <>
      <p className="px-1 text-subhead text-secondary">This is what was understood. Correct what isn’t right. Your week changes only when you press the button at the end.</p>

      {own.preview!.notes.length > 0 && (
        <ul className="card space-y-2 p-4 text-subhead break-words">
          {own.preview!.notes.map((note) => <li key={note} className="flex gap-2"><Icon name="alert" className="size-5 text-orange" /><span className="min-w-0 flex-1">{note}</span></li>)}
        </ul>
      )}

      {days.map((day) => {
        const here = inOrder(meals).filter((m) => m.date === day)
        const off = (old?.entries ?? []).filter((e) => e.date === day && !here.some((m) => m.recipeId === e.recipeId && m.slot === e.slot))
        const free = SLOTS.filter((s) => !here.some((m) => m.slot === s))
        const isOut = diningOut.includes(day)
        const wasWritten = own.preview!.meals.some((m) => m.date === day) || own.preview!.diningOut.includes(day)
        const canKeep = here.length === 0 && !isOut && off.some((e) => kept(draft, e, 0))
        return (
          <Group key={day} title={dayLabel(day)}>
            {here.map((m) => <MealRow key={m.key} draft={draft} meal={m} onChange={() => setChanging(m)} />)}
            {here.length === 0 && (
              <p className="flex items-center gap-2 px-4 py-3">
                {isOut ? <><Icon name="fork" className="size-5 text-orange" />Dining Out</> : <span className="text-secondary">No meal.{!wasWritten && ' You didn’t write anything for this day.'}</span>}
              </p>
            )}
            {off.length > 0 && (
              <p className="px-4 py-2.5 text-footnote text-secondary">Comes off the plan: {off.map((e) => `${e.recipe?.name ?? 'a meal'} (${e.isLeftover ? 'leftovers, ' : ''}${e.slot.toLowerCase()})`).join(', ')}</p>
            )}
            <div className="flex flex-wrap divide-x divide-line text-subhead text-tint">
              {canKeep && <button type="button" onClick={() => keep(day)} aria-label={`Keep It, ${dayLabel(day)}`} className="min-h-11 flex-1 px-4 text-left whitespace-nowrap">Keep It</button>}
              {free.length > 0 && (
                <button type="button" aria-label={`Add a Meal, ${dayLabel(day)}`} className="min-h-11 flex-1 px-4 text-left whitespace-nowrap"
                  onClick={() => setChanging({ key: nextKey, date: day, slot: free.at(-1)!, wrote: '', source: 'Choose' })}>Add a Meal</button>
              )}
              {here.length === 0 && (
                <button type="button" onClick={() => eatOut(day, !isOut)} aria-label={`${isOut ? 'Not Dining Out' : 'Dining Out'}, ${dayLabel(day)}`} className="min-h-11 flex-1 px-4 text-left whitespace-nowrap">
                  {isOut ? 'Not Dining Out' : 'Dining Out'}
                </button>
              )}
            </div>
          </Group>
        )
      })}

      <Group title="Groceries" footer="Then everything these meals need is checked off on the grocery list. Regular items, and what you added to the list yourself, stay to buy.">
        <label className="flex min-h-13 cursor-pointer items-center justify-between gap-3 px-4 py-2">
          We already have the groceries
          <input type="checkbox" checked={draft.bought} onChange={(e) => setDraft((d) => ({ ...d, bought: e.target.checked }))} className="switch" />
        </label>
      </Group>

      <div className="space-y-3">
        {open.length > 0 && <p className="px-1 text-center text-subhead text-orange">Something is still open for {[...new Set(open)].join(', ')}.</p>}
        <button type="button" onClick={save} disabled={saving || open.length > 0 || meals.length === 0} className="btn min-h-13 w-full bg-tint-fill text-white">
          {saving ? 'Saving…' : old ? 'Replace This Week' : 'Save This Week'}
        </button>
        <Problem className="text-center">{error}</Problem>
        <button type="button" onClick={onRewrite} disabled={saving} className="btn w-full bg-fill">Change What I Wrote</button>
      </div>

      {changing && (
        <ChangeOwnMeal key={changing.key} week={week} draft={draft} meal={changing} isNew={!isIn(changing)} onMove={(to) => move(changing, to)}
          onChoose={(from, added) => choose(changing, from, added)} onRemove={() => remove(changing)} onClose={() => setChanging(null)} />
      )}
    </>
  )
}

function MealRow({ draft, meal, onChange }: { draft: Draft; meal: OwnMeal; onChange: () => void }) {
  const shown = recipeOf(draft, meal)
  const added = meal.newRecipe !== undefined ? draft.recipes[meal.newRecipe] : undefined
  const decide = toDecide(draft.meals, meal)
  const of = meal.source === 'Leftovers' ? draft.meals.find((m) => m.key === meal.leftoverOf) : undefined
  const link = meal.source === 'Leftovers' ? undefined : shown.sourceUrl ?? meal.link
  return (
    <div className="space-y-2 px-4 py-3 break-words">
      <div className="flex items-start gap-3">
        <FoodImage recipe={shown} className="size-16 shrink-0 rounded-xl" emojiClass="text-3xl" />
        <div className="min-w-0 flex-1">
          <p className="text-footnote text-secondary">
            {meal.slot} · {of ? `Leftovers of ${dayName(of.date)}’s ${of.slot.toLowerCase()}` : FROM[meal.source]}
            {link && <> · <a href={link} target="_blank" rel="noreferrer" className="link">{hostOf(link)}</a></>}
          </p>
          <h3 className="font-semibold text-balance">{shown.name}</h3>
          {meal.wrote && meal.wrote !== shown.name && <p className="text-footnote text-secondary">You wrote “{meal.wrote}”</p>}
        </div>
        <button type="button" onClick={onChange} aria-label={`${meal.source === 'Choose' ? 'Choose' : 'Change'} ${meal.slot.toLowerCase()}, ${meal.wrote || shown.name}`}
          className={meal.source === 'Choose' ? 'btn shrink-0 bg-tint-fill px-4 text-subhead text-white' : 'min-h-11 shrink-0 text-subhead font-semibold text-tint'}>
          {meal.source === 'Choose' ? 'Choose' : 'Change'}
        </button>
      </div>
      {decide && <p className="text-footnote font-semibold text-orange">{decide}</p>}
      {meal.note && <p className="text-footnote text-secondary">{meal.note}</p>}
      {added && added.ingredients.length + added.steps.length > 0 && (
        <details className="group text-subhead">
          <summary className="flex min-h-11 list-none items-center gap-1 text-tint [&::-webkit-details-marker]:hidden">
            {added.ingredients.length} Ingredients, {added.steps.length} {added.steps.length === 1 ? 'Step' : 'Steps'}<Icon name="down" className="size-4 group-open:rotate-180" />
          </summary>
          <ul className="list-disc space-y-0.5 pl-5">
            {added.ingredients.map((i, n) => <li key={n}>{i.amount ? `${i.amount} ` : ''}{i.name}</li>)}
          </ul>
          <ol className="mt-3 list-decimal space-y-1.5 pl-5">
            {added.steps.map((s, n) => <li key={n}>{s.text}</li>)}
          </ol>
        </details>
      )}
    </div>
  )
}
