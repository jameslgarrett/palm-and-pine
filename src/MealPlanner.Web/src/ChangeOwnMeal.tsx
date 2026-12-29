import { useState, type FormEvent, type ReactNode } from 'react'
import { api, type RecipeInput, type SavedRecipe } from './api'
import { addDays, dayLabel, dayName, iso, parseIso } from './dates'
import { Icon } from './Icon'
import { cookedBefore, onlyAName, recipeOf, type Draft, type OwnMeal } from './ownWeek'
import { RecipePickerModal } from './RecipePickerModal'
import { SLOTS } from './slots'
import { Group, PopUp, Sheet } from './ui'

/** Corrects one meal of somebody's own plan before it is saved: when it is, and which recipe. `onChoose` gets a recipe the household didn't have in `added`. */
export function ChangeOwnMeal({ week, draft, meal, isNew, onMove, onChoose, onRemove, onClose }: {
  week: string; draft: Draft; meal: OwnMeal; isNew: boolean
  onMove: (to: { date?: string; slot?: string }) => void
  onChoose: (from: Partial<OwnMeal>, added?: { recipe: RecipeInput } | { saved: SavedRecipe }) => void
  onRemove: () => void; onClose: () => void
}) {
  const [picking, setPicking] = useState(false)
  const [link, setLink] = useState('')
  const [name, setName] = useState(meal.wrote.replace(/https?:\S+/g, '').trim())
  const [unread, setUnread] = useState(meal.link)   // a link whose page could not be read. It is kept with the name
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')

  async function look(work: () => Promise<void>, failed: string) {
    setBusy(true); setError('')
    try { await work() } catch { setError(failed) } finally { setBusy(false) }
  }
  const pick = (id: string) => look(async () => {
    setPicking(false)
    const saved = await api.recipe(id)
    onChoose({ source: 'Saved', recipeId: id }, { saved })
  }, 'That recipe could not be opened. Please try again.')
  function readLink(e: FormEvent) {
    e.preventDefault()
    if (!link.trim()) return
    look(async () => {
      const page = await api.importRecipe(link.trim())
      if (page.alreadySaved) onChoose({ source: 'Saved', recipeId: page.alreadySaved.id }, { saved: await api.recipe(page.alreadySaved.id) })
      else if (page.recipe) onChoose({ source: 'Link' }, { recipe: page.recipe })
      else { setUnread(page.sourceUrl); setError(`${page.problem} You can still use a name only. The link is kept with it.`) }
    }, 'That link could not be read. Check it for typing mistakes.')
  }
  function useName(e: FormEvent) {
    e.preventDefault()
    if (name.trim()) onChoose({ source: 'Name' }, { recipe: onlyAName(name.trim(), unread) })
  }

  if (picking) {
    const before = cookedBefore(draft.meals, meal)
    return (
      <RecipePickerModal title={`${dayName(meal.date)} ${meal.slot}`} meal={meal} onPick={pick} onClose={() => setPicking(false)}
        first={before.length > 0 && (
          <Group title="Leftovers of" footer="You cook that much more of it the first time.">
            {before.map((m) => (
              <button key={m.key} type="button" onClick={() => onChoose({ source: 'Leftovers', leftoverOf: m.key })} className="flex min-h-12 w-full items-center gap-3 px-4 py-2 text-left">
                <span className="min-w-0 flex-1">
                  <span className="block text-subhead font-medium">{recipeOf(draft, m).name}</span>
                  <span className="block text-footnote text-secondary">{dayName(m.date)}’s {m.slot.toLowerCase()}</span>
                </span>
                <Icon name="plus" className="size-4 shrink-0 text-tint" />
              </button>
            ))}
          </Group>
        )} />
    )
  }

  return (
    <Sheet title={isNew ? 'Add a Meal' : meal.wrote || recipeOf(draft, meal).name} onClose={onClose}>
      <div className="space-y-5 overflow-y-auto px-4 pb-6 short:overflow-visible">
        <div className="flex flex-wrap gap-2">
          <PopUp label="Day" value={meal.date} onChange={(date) => onMove({ date })}>
            {Array.from({ length: 7 }, (_, i) => iso(addDays(parseIso(week), i))).map((d) => <option key={d} value={d}>{dayLabel(d)}</option>)}
          </PopUp>
          <PopUp label="Meal" value={meal.slot} onChange={(slot) => onMove({ slot })}>
            {SLOTS.map((s) => <option key={s} value={s}>{s}</option>)}
          </PopUp>
        </div>
        <Group title={isNew ? 'Which Recipe?' : 'Use Another Recipe'} footer="With only a name, you can add the ingredients and steps later.">
          <button type="button" onClick={() => setPicking(true)} disabled={busy} className="flex min-h-12 w-full items-center justify-between px-4 text-left text-tint disabled:opacity-40">
            Your Recipes{cookedBefore(draft.meals, meal).length > 0 && ' or Leftovers'}<Icon name="right" className="size-4 text-secondary" />
          </button>
          <Row onSubmit={readLink} button="Read Link" disabled={busy || !link.trim()}>
            <input type="text" inputMode="url" autoCapitalize="none" autoCorrect="off" value={link} onChange={(e) => setLink(e.target.value)} aria-label="Recipe link" placeholder="Paste a link" className="row-field min-w-0 flex-1" />
          </Row>
          <Row onSubmit={useName} button="Use Name" disabled={busy || !name.trim()}>
            <input type="text" value={name} onChange={(e) => setName(e.target.value)} maxLength={300} aria-label="Only a name" placeholder="Only a name" className="row-field min-w-0 flex-1" />
          </Row>
        </Group>
        {error && <p role="alert" className="px-1 text-subhead text-red">{error}</p>}
        {!isNew && <button type="button" onClick={onRemove} className="btn w-full bg-fill text-red">Remove This Meal</button>}
      </div>
    </Sheet>
  )
}

function Row({ onSubmit, button, disabled, children }: { onSubmit: (e: FormEvent) => void; button: string; disabled: boolean; children: ReactNode }) {
  return (
    <form onSubmit={onSubmit} className="flex items-center">
      {children}
      <button type="submit" disabled={disabled} className="min-h-12 shrink-0 px-4 text-subhead font-semibold text-tint disabled:opacity-40">{button}</button>
    </form>
  )
}
