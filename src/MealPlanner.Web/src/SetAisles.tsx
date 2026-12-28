import { useState } from 'react'
import { lookUpAt, type PlacedItem } from './aisles'
import { Icon } from './Icon'
import { Problem, Sheet } from './ui'

/** Says in which aisle of a store each item is, for this list and every later one. `onSave` throws when it fails. */
export function SetAisles({ store, items, onSave, onClose }: {
  store: string; items: PlacedItem[]; onSave: (aisles: { lineId: string; aisle: string }[]) => Promise<void>; onClose: () => void
}) {
  const [typed, setTyped] = useState<Record<string, string>>({})
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const lookUp = lookUpAt(store)
  const aisleOf = (item: PlacedItem) => typed[item.id] ?? item.aisle?.name ?? ''
  const changed = items.filter((i) => aisleOf(i).trim() !== (i.aisle?.name ?? ''))

  async function save() {
    setBusy(true); setError('')
    try { await onSave(changed.map((i) => ({ lineId: i.id, aisle: aisleOf(i) }))) }
    catch { setError('Could not save the aisles. Please try again.'); setBusy(false) }
  }

  return (
    <Sheet title={`Aisles at ${store}`} onClose={onClose} closeOnBackdrop={changed.length === 0}>
      <form onSubmit={(e) => { e.preventDefault(); void save() }} className="flex min-h-0 flex-col">
        <div className="space-y-4 overflow-y-auto px-5 pb-4">
          <p className="text-subhead text-secondary">
            {lookUp ? `Tap Find at ${store} to see where an item is. Choose your own store there first.` : 'Look at the signs in the store, or in the store’s own app.'}
            {' '}Type the aisle once, and every later list has it.
          </p>
          <ul className="card divide-y divide-line">
            {items.map((item) => (
              <li key={item.id} className="flex min-h-13 items-center gap-3 py-2 pr-3 pl-4">
                <span className="min-w-0 flex-1">
                  {item.name}
                  {lookUp && (
                    <a href={lookUp(item.name)} target="_blank" rel="noreferrer" aria-label={`Find at ${store}: ${item.name}`}
                      className="tap flex w-fit items-center gap-1 text-footnote text-tint">Find at {store}<Icon name="open" className="size-3.5" /></a>
                  )}
                </span>
                <input value={aisleOf(item)} onChange={(e) => setTyped({ ...typed, [item.id]: e.target.value })} aria-label={`Aisle of ${item.name}`}
                  placeholder="Aisle" maxLength={30} autoComplete="off" autoCapitalize="words" className="field w-28 shrink-0 text-center" />
              </li>
            ))}
          </ul>
        </div>
        <div className="space-y-2 px-5 pt-1 pb-6">
          <button type="submit" disabled={busy || changed.length === 0} className="btn min-h-13 w-full bg-tint-fill text-white">{busy ? 'Saving…' : 'Save Aisles'}</button>
          <Problem className="text-center">{error}</Problem>
        </div>
      </form>
    </Sheet>
  )
}
