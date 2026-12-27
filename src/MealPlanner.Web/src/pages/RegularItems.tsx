import { useCallback, useEffect, useState } from 'react'
import { Link } from 'react-router'
import { api, HttpError, type RegularItem } from '../api'
import { addDays, iso, nextWeek, parseIso, thisWeek, weekRange } from '../dates'
import { Icon } from '../Icon'
import { SuggestedItems } from '../SuggestedItems'
import { Group, Note, Page, PopUp, Problem } from '../ui'
import { useAnswer } from '../useAnswer'

const MOST_WEEKS = 12

/** What the household buys whatever is for dinner. Each week's grocery list has what is due that week. */
export default function RegularItems() {
  const [items, show] = useAnswer<RegularItem[] | null>(null)
  const [stores, setStores] = useState<string[]>([])
  const [text, setText] = useState('')
  const [open, setOpen] = useState<string>()
  const [busy, setBusy] = useState(false)
  const [msg, setMsg] = useState('')
  const [error, setError] = useState('')

  const load = useCallback(() => show(api.regularItems()), [show])
  useEffect(() => {
    load().catch(() => setError('Could not load your regular items. Reload this page to try again.'))
    api.stores().then((all) => setStores(all.map((s) => s.name))).catch(() => {})   // without them, an item keeps its store
  }, [load])

  async function run(action: () => Promise<string>) {
    setBusy(true); setMsg(''); setError('')
    try { setMsg(await action()); await load(); return true }
    catch (e) { setError(e instanceof HttpError && e.status < 500 ? e.message : 'That didn’t work. Please try again.'); return false }
    finally { setBusy(false) }
  }
  const add = () => run(async () => {
    const { added, alreadyThere } = await api.addRegularItems(text)
    setText('')
    return [added > 0 && `Added ${added}, for every week. Tap one to change that.`, alreadyThere > 0 && `${alreadyThere} ${alreadyThere === 1 ? 'was' : 'were'} there already.`].filter(Boolean).join(' ')
  })

  return (
    <Page title="Regular Items" subtitle="What you buy whatever is for dinner">
      <Link to="/settings" className="tap inline-flex items-center gap-1 text-tint"><Icon name="left" className="size-4" />Household</Link>
      <p className="px-1 text-subhead text-secondary">
        Milk, coffee, paper towels: each week’s grocery list has the ones that are due. If you don’t need one this time,
        remove it from that list. It is back the next time.
      </p>
      <form onSubmit={(e) => { e.preventDefault(); void add() }} className="card space-y-2 p-4">
        <textarea value={text} onChange={(e) => setText(e.target.value)} rows={2} aria-label="What you buy regularly" maxLength={4000}
          placeholder="Milk, eggs, coffee, paper towels" className="field field-sizing-content min-h-20" />
        <div className="flex items-center justify-between gap-3">
          <p className="text-footnote text-secondary">One item or a whole list, with commas or on lines of their own.</p>
          <button type="submit" disabled={busy || !text.trim()} className="btn bg-tint-fill text-white">Add</button>
        </div>
      </form>
      <div role="status" className="px-1 text-subhead text-green empty:hidden">{msg}</div>
      {!open && <Problem className="px-1">{error}</Problem>}

      <SuggestedItems onAnswer={() => { load().catch(() => {}) }} />
      {items?.length === 0 && <Note>Nothing here yet. Add what you always buy above.</Note>}
      {items && items.length > 0 && (
        <Group>
          {items.map((item) => (
            <div key={item.id}>
              <button type="button" aria-expanded={open === item.id} onClick={() => { setOpen(open === item.id ? undefined : item.id); setMsg(''); setError('') }}
                className="flex min-h-13 w-full items-center gap-3 px-4 py-2 text-left">
                <span className="min-w-0 flex-1 break-words">{item.name}<span className="block text-footnote text-secondary">{inShort(item)}</span></span>
                <Icon name="right" className={`size-4 text-secondary ${open === item.id ? 'rotate-90' : ''}`} />
              </button>
              {open === item.id && (
                <Edit item={item} stores={stores} busy={busy} error={error}
                  onSave={async (changed) => { if (await run(async () => { await api.saveRegularItem(changed); return `${changed.name.trim()} is saved.` })) setOpen(undefined) }}
                  onRemove={async () => { if (await run(async () => { await api.removeRegularItem(item.id); return `${item.name} is no regular item any more.` })) setOpen(undefined) }} />
              )}
            </div>
          ))}
        </Group>
      )}
    </Page>
  )
}

const often = (weeks: number) => (weeks === 1 ? 'Every week' : `Every ${weeks} weeks`)
const called = (week: string) => (week === thisWeek() ? 'This week' : week === nextWeek() ? 'Next week' : weekRange(week))

/** "1 gallon · Every 2 weeks, next week · Walmart" */
function inShort({ amount, everyWeeks, nextWeek: next, store }: RegularItem) {
  const starts = everyWeeks > 1 || next > thisWeek()
  return [amount, starts ? `${often(everyWeeks)}, next: ${called(next).replace(/^[TN]/, (c) => c.toLowerCase())}` : often(everyWeeks), store].filter(Boolean).join(' · ')
}

function Edit({ item, stores, busy, error, onSave, onRemove }: {
  item: RegularItem; stores: string[]; busy: boolean; error: string; onSave: (item: RegularItem) => void; onRemove: () => void
}) {
  const [draft, setDraft] = useState(item)
  const set = (change: Partial<RegularItem>) => setDraft((d) => ({ ...d, ...change }))
  const weeks = Array.from({ length: Math.max(draft.everyWeeks, 4) }, (_, n) => iso(addDays(parseIso(thisWeek()), 7 * n)))
  if (!weeks.includes(draft.nextWeek)) weeks.push(draft.nextWeek)
  const known = draft.store && !stores.includes(draft.store) ? [...stores, draft.store] : stores

  return (
    <form onSubmit={(e) => { e.preventDefault(); onSave(draft) }} aria-label={item.name} className="space-y-3 px-4 pt-1 pb-4">
      <div className="flex gap-2">
        <input value={draft.name} onChange={(e) => set({ name: e.target.value })} aria-label="Name" maxLength={80} className="field min-w-0 flex-2" />
        <input value={draft.amount ?? ''} onChange={(e) => set({ amount: e.target.value })} aria-label="Amount" placeholder="Amount" maxLength={40} className="field min-w-0 flex-1" />
      </div>
      <div className="flex flex-wrap gap-2">
        <PopUp label="How often" value={draft.everyWeeks} onChange={(v) => set({ everyWeeks: Number(v) })}>
          {Array.from({ length: MOST_WEEKS }, (_, n) => <option key={n} value={n + 1}>{often(n + 1)}</option>)}
        </PopUp>
        <PopUp label="Next time" value={draft.nextWeek} onChange={(v) => set({ nextWeek: v })}>
          {weeks.map((w) => <option key={w} value={w}>{draft.everyWeeks === 1 ? `From ${called(w).replace(/^[TN]/, (c) => c.toLowerCase())} on` : `Next: ${called(w)}`}</option>)}
        </PopUp>
        <PopUp label="Store" value={draft.store ?? ''} onChange={(v) => set({ store: v || null })}>
          <option value="">Usual store</option>
          {known.map((s) => <option key={s} value={s}>{s}</option>)}
        </PopUp>
      </div>
      <Problem>{error}</Problem>
      <div className="flex justify-between gap-2">
        <button type="button" onClick={onRemove} disabled={busy} className="btn bg-fill text-red">Remove</button>
        <button type="submit" disabled={busy || !draft.name.trim()} className="btn bg-tint-fill text-white">Save</button>
      </div>
    </form>
  )
}
