import { useState } from 'react'
import { did } from './analytics'
import { api, HttpError, type EarlierWeek } from './api'
import { thisWeek, weekRange } from './dates'
import { Icon } from './Icon'
import { Sheet } from './ui'

/** Chooses an earlier week to plan this one like. `onTaken`: somebody else has planned this one in the meantime. */
export function RepeatWeek({ week, weeks, onDone, onTaken, onClose }: {
  week: string; weeks: EarlierWeek[]; onDone: () => void; onTaken: () => void; onClose: () => void
}) {
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')

  async function repeat(from: EarlierWeek) {
    setBusy(true); setError('')
    try { await api.repeatWeek(from.id, week); did('week planned', 'repeated'); onDone() }
    catch (e) {
      const taken = e instanceof HttpError && e.status === 409
      setError(taken ? 'Somebody planned this week in the meantime. Close this to see it.' : 'That didn’t work. Please try again.')
      if (taken) onTaken()
    }
    finally { setBusy(false) }
  }

  const year = (w: string) => (w.slice(0, 4) === thisWeek().slice(0, 4) ? '' : `, ${w.slice(0, 4)}`)
  return (
    <Sheet title="Repeat an Earlier Week" onClose={onClose}>
      <p className="px-5 pb-3 text-subhead text-secondary">Its meals go on the same days of {weekRange(week)}. You can change them afterwards.</p>
      {error && <p role="alert" className="px-5 pb-3 text-subhead text-red">{error}</p>}
      <ul className="space-y-3 overflow-y-auto px-4 pb-5 short:overflow-visible">
        {weeks.map((w) => (
          <li key={w.id}>
            <button type="button" onClick={() => repeat(w)} disabled={busy} className="card flex w-full items-center gap-3 p-4 text-left disabled:opacity-40">
              <span className="min-w-0 flex-1">
                <span className="block font-semibold">{weekRange(w.weekStart)}{year(w.weekStart)}</span>
                <span className="block text-subhead text-secondary">{w.meals.join(' · ')}</span>
              </span>
              <Icon name="right" className="size-4 shrink-0 text-secondary" />
            </button>
          </li>
        ))}
      </ul>
    </Sheet>
  )
}
