import { useCallback, useEffect, useState } from 'react'
import { api, HttpError, type Calendars } from './api'
import { dayLabel } from './dates'
import { Spinner } from './Spinner'
import { Group } from './ui'
import { useAnswer } from './useAnswer'

// Household settings card: the calendars that tell planning which evenings have little time for cooking.
export default function CalendarSettings() {
  const [saved, show] = useAnswer<Calendars | null>(null)   // null while they are read, which can take some seconds
  const [name, setName] = useState('')
  const [address, setAddress] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')

  const load = useCallback(() => show(api.calendars()).catch(() => setError('Could not load the calendars.')), [show])
  useEffect(() => { load() }, [load])

  async function run(action: () => Promise<unknown>) {
    setBusy(true); setError('')
    try { await action(); await load() }
    catch (e) { setError(e instanceof HttpError && e.status === 400 ? e.message : 'That didn’t work. Please try again.') }
    finally { setBusy(false) }
  }
  const add = () => run(async () => { await api.addCalendar(name, address); setName(''); setAddress('') })

  return (
    <Group title="Busy Evenings" footer="Only the days are used. What the events are is never saved, shown or sent to the planner.">
      <p className="px-4 py-3 text-subhead text-secondary">
        Connect a calendar, and evenings with something between 5 and 8 PM get a quick dinner. Paste its private link, the one
        that ends in .ics.
      </p>
      {!saved && !error && <p className="px-4 py-3 text-secondary">Reading your calendars…</p>}
      {saved?.calendars.map((c) => (
        <div key={c.id} className="flex min-h-13 items-center justify-between gap-3 px-4 py-2">
          <div className="min-w-0">
            <div>{c.name}</div>
            <div className={`text-footnote ${c.problem ? 'text-red' : 'truncate text-secondary'}`}>{c.problem ?? c.host}</div>
          </div>
          <button type="button" onClick={() => run(() => api.removeCalendar(c.id))} disabled={busy} aria-label={`Remove ${c.name}`} className="tap text-subhead text-red">Remove</button>
        </div>
      ))}
      {saved && saved.calendars.length > 0 && (
        <div className="px-4 py-3">
          <div className="text-footnote font-semibold text-secondary">Next 14 Days</div>
          <div>{saved.evenings.length > 0 ? saved.evenings.map(dayLabel).join(' · ') : 'No busy evenings'}</div>
        </div>
      )}
      <form onSubmit={(e) => { e.preventDefault(); add() }} className="space-y-2 px-4 py-3">
        <input value={name} onChange={(e) => setName(e.target.value)} maxLength={100} placeholder="Name, such as Work" aria-label="Calendar name" className="field" />
        <input value={address} onChange={(e) => setAddress(e.target.value)} inputMode="url" autoComplete="off" autoCapitalize="none" autoCorrect="off" spellCheck={false}
          placeholder="Private link" aria-label="Private calendar link" className="field" />
        <button type="submit" disabled={busy || !name.trim() || !address.trim()} className="btn w-full bg-tint-fill text-white">{busy ? <><Spinner />Reading…</> : 'Add Calendar'}</button>
        {error && <p role="alert" className="text-subhead text-red">{error}</p>}
      </form>
    </Group>
  )
}
