import { useState } from 'react'
import type { ShoppingItem } from './api'
import { Group, Sheet } from './ui'
import { ZONES, zoneLabel } from './zones'

/** Puts an item into another part of the store, or into another store, on this list and on every later one. */
export function MoveItem({ item, category, stores, onMove, onClose }: {
  item: ShoppingItem; category: string; stores: string[]; onMove: (category: string | null, store: string | null) => Promise<void>; onClose: () => void
}) {
  const [zone, setZone] = useState(category)
  const [store, setStore] = useState(item.moved?.store ?? '')
  const [busy, setBusy] = useState(false)
  // What nobody chose stays up to the app, so it can still learn better.
  const chosen = zone !== category || item.moved?.category ? zone : null
  const same = zone === category && store === (item.moved?.store ?? '')

  async function move(to: string | null, at: string | null) {
    setBusy(true)
    await onMove(to, at).finally(() => setBusy(false))
  }

  return (
    <Sheet title={`Move ${item.name}`} onClose={onClose}>
      <div className="space-y-5 overflow-y-auto px-5 pb-6">
        <Group footer="It goes there on every list from now on.">
          <label className="flex min-h-13 items-center justify-between gap-3 px-4">
            Part of the Store
            <select aria-label="Part of the store" value={zone} onChange={(e) => setZone(e.target.value)} className="min-h-11 min-w-0 bg-transparent text-right text-tint">
              {ZONES.map((z) => <option key={z} value={z}>{zoneLabel(z)}</option>)}
            </select>
          </label>
          {stores.length > 1 && (
            <label className="flex min-h-13 items-center justify-between gap-3 px-4">
              Store
              <select aria-label="Store" value={store} onChange={(e) => setStore(e.target.value)} className="min-h-11 min-w-0 bg-transparent text-right text-tint">
                <option value="">Automatic</option>
                {stores.map((s) => <option key={s} value={s}>{s}</option>)}
              </select>
            </label>
          )}
        </Group>
        <div className="space-y-3">
          <button type="button" onClick={() => move(chosen, store || null)} disabled={busy || same} className="btn min-h-13 w-full bg-tint-fill text-white">Move</button>
          {item.moved && <button type="button" onClick={() => move(null, null)} disabled={busy} className="btn min-h-13 w-full bg-fill">Put Back Where It Was</button>}
        </div>
      </div>
    </Sheet>
  )
}
