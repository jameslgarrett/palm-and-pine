import { useEffect, useRef, useState, type ReactNode } from 'react'
import { Link } from 'react-router'
import { api, type Reminders } from './api'
import { fmtTime } from './time'
import { Group } from './ui'

const EARLY = [{ minutes: 0, label: 'When It’s Time' }, { minutes: 15, label: '15 Minutes Before' }, { minutes: 30, label: '30 Minutes Before' }, { minutes: 60, label: '1 Hour Before' }]

const DAYS = ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday', 'Sunday']

type Store = { load: () => Promise<Reminders & { dinnerTime: string }>; save: (r: Reminders) => Promise<void> }
const OWN: Store = { load: api.reminders, save: api.saveReminders }

/** Profile card: what this person's phone reminds them of. Each change is saved right away. `of`: somebody else's, whom a master admin helps. */
export default function ReminderSettings({ of }: { of?: Store }) {
  const { load, save } = of ?? OWN
  const [mine, setMine] = useState<Reminders>()
  const [dinnerTime, setDinnerTime] = useState('')
  const [error, setError] = useState('')
  const saving = useRef(Promise.resolve())

  useEffect(() => {
    let left = false   // an answer that comes late must not undo a choice
    load().then(({ dinnerTime, ...r }) => { if (!left) { setDinnerTime(dinnerTime); setMine(r) } })
      .catch(() => { if (!left) setError('Could not load the reminders. Reload this page to try again.') })
    return () => { left = true }
  }, [load])

  function change(part: Partial<Reminders>) {
    if (!mine) return
    const next = { ...mine, ...part }
    setMine(next); setError('')
    // One after the other, so that the last choice is the one that stays.
    saving.current = saving.current.then(() => save(next)).catch(() => setError('That wasn’t saved. Check your connection, and choose it again.'))
  }

  return (
    <Group title="Reminders" footer={of ? <>
      Each change is saved right away. They come to the devices where this person’s own notifications are on, and only they can turn those on.
      {dinnerTime && <> Dinner is at {fmtTime(dinnerTime)}.</>}
    </> : <>
      They come to every device where your notifications are on. Those for dinner come only when you’re home for it.
      {dinnerTime && <> Dinner is at {fmtTime(dinnerTime)}. Change that under <Link to="/settings" className="link">Household</Link>.</>}
    </>}>
      {mine && (
        <>
          <Row label="Start Cooking" about="Slow dinners take 2 hours or more.">
            <select aria-label="Start cooking" value={mine.start} onChange={(e) => change({ start: e.target.value as Reminders['start'] })} className={VALUE}>
              <option value="Off">Off</option>
              <option value="SlowDinners">Slow Dinners</option>
              <option value="EveryDinner">Every Dinner</option>
            </select>
          </Row>
          {mine.start !== 'Off' && (
            <Row label={of ? 'Remind Them' : 'Remind Me'}>
              <select aria-label={of ? 'Remind them' : 'Remind me'} value={mine.minutesEarly} onChange={(e) => change({ minutesEarly: Number(e.target.value) })} className={VALUE}>
                {EARLY.map((e) => <option key={e.minutes} value={e.minutes}>{e.label}</option>)}
              </select>
            </Row>
          )}
          <Row label="Take Meat Out of the Freezer" about="The evening before you cook it.">
            <input type="checkbox" role="switch" checked={mine.takeOut} onChange={(e) => change({ takeOut: e.target.checked })} className="switch" />
          </Row>
          {mine.takeOut && (
            <Row label="Evening Before, At">
              <input type="time" value={mine.takeOutTime.slice(0, 5)} onChange={(e) => e.target.value && change({ takeOutTime: e.target.value })} className={VALUE} />
            </Row>
          )}
          <Row label="Plan Next Week" about="Only if it has no meals yet.">
            <select aria-label="Plan next week" value={mine.planDay ?? ''} onChange={(e) => change({ planDay: e.target.value || null })} className={VALUE}>
              <option value="">Off</option>
              {DAYS.map((d) => <option key={d}>{d}</option>)}
            </select>
          </Row>
          {mine.planDay && (
            <Row label={`On ${mine.planDay}, At`}>
              <input type="time" value={mine.planTime.slice(0, 5)} onChange={(e) => e.target.value && change({ planTime: e.target.value })} className={VALUE} />
            </Row>
          )}
        </>
      )}
      {error && <p role="alert" className="px-4 py-3 text-subhead text-red">{error}</p>}
    </Group>
  )
}

const VALUE = 'min-h-11 min-w-0 bg-transparent text-right text-tint'

function Row({ label, about, children }: { label: string; about?: string; children: ReactNode }) {
  return (
    <label className="flex min-h-13 items-center justify-between gap-3 px-4 py-1">
      <span>{label}{about && <span className="block text-footnote text-secondary">{about}</span>}</span>
      {children}
    </label>
  )
}
