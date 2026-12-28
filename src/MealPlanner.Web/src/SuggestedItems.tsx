import { useCallback, useEffect, useState } from 'react'
import { Link } from 'react-router'
import { api, HttpError, type SuggestedItem } from './api'
import { nextWeek, thisWeek, weekRange } from './dates'
import { Problem } from './ui'
import { useAnswer } from './useAnswer'

/**
 * Offers to make what somebody keeps adding by hand a regular item. Without a connection, or with nothing to offer, it shows
 * nothing.
 * @param added How many items were added since the page was opened: one more may make a row of weeks.
 * @param most How many to offer at once. The others come up after an answer.
 */
export function SuggestedItems({ added = 0, most, onAnswer }: { added?: number; most?: number; onAnswer?: () => void }) {
  const [items, show] = useAnswer<SuggestedItem[]>([])
  const [busy, setBusy] = useState(false)
  const [msg, setMsg] = useState('')
  const [error, setError] = useState('')
  const load = useCallback(() => show(api.suggestedItems()), [show])
  useEffect(() => { load().catch(() => {}) }, [load, added])

  async function answer({ name }: SuggestedItem, add: boolean) {
    setBusy(true); setMsg(''); setError('')
    try {
      const { nextWeek: next } = await api.answerSuggestedItem(name, add)
      setMsg(add && next ? `${name} is on every list ${from(next)}.` : `The app won’t ask about ${name} again.`)
      await load().catch(() => {})
      onAnswer?.()
    } catch (e) { setError(e instanceof HttpError && e.status < 500 ? e.message : 'That didn’t work. Please try again.') }
    finally { setBusy(false) }
  }

  if (items.length === 0 && !msg) return null
  return (
    <section aria-label="Suggested regular items" className="card divide-y divide-line print:hidden">
      {items.slice(0, most).map((item) => (
        <div key={item.name} className="space-y-3 p-4">
          <p><span className="font-semibold break-words">Buy {item.name} every week?</span>
            <span className="block text-footnote text-secondary">You added it {item.weeks} weeks in a row. As a regular item, it is on each week’s list by itself.</span></p>
          <div className="flex flex-wrap gap-2">
            <button type="button" disabled={busy} onClick={() => answer(item, true)} aria-label={`Every Week, buy ${item.name}`} className="btn bg-tint-fill text-white">Every Week</button>
            <button type="button" disabled={busy} onClick={() => answer(item, false)} aria-label={`No Thanks, don’t make ${item.name} a regular item`} className="btn bg-fill text-tint">No Thanks</button>
          </div>
        </div>
      ))}
      {(msg || error) && (
        <div className="p-4 text-subhead">
          <Problem>{error}</Problem>
          <p role="status" className="empty:hidden">{msg}{msg && most && <> <Link to="/regular-items" className="link">Regular items</Link></>}</p>
        </div>
      )}
    </section>
  )
}

const from = (week: string) => (week === thisWeek() ? 'from this week on' : week === nextWeek() ? 'from next week on' : `from ${weekRange(week)} on`)
