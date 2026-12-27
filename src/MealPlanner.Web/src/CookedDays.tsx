import { useEffect, useState } from 'react'
import { did } from './analytics'
import { api } from './api'
import { dayLabel, today } from './dates'
import { Opinions } from './HowWasIt'
import { Icon } from './Icon'
import { Group } from './ui'
import { useAnswer } from './useAnswer'

const FEW = 3

/** The days a recipe was cooked, below what everybody thought of it. Planned meals count by themselves; this is for what went differently. */
export function CookedDays({ recipeId }: { recipeId: string }) {
  const now = today()
  const [days, show] = useAnswer<string[] | null>(null)   // the latest first
  const [day, setDay] = useState(now)
  const [showAll, setShowAll] = useState(false)
  const [error, setError] = useState('')

  useEffect(() => { show(api.cookedDays(recipeId).catch(() => null)) }, [recipeId, show])

  async function say(date: string, cooked: boolean) {
    setError('')
    try {
      await show(api.sayCooked(recipeId, date, cooked))
      if (cooked) did('dinner cooked')
    }
    catch { setError('That was not saved. Please try again.') }
  }

  if (!days) return null
  const label = (d: string) => dayLabel(d) + (d.slice(0, 4) === now.slice(0, 4) ? '' : `, ${d.slice(0, 4)}`)
  return (
    <>
      <Opinions recipeId={recipeId} cooked={days.length > 0} />
      <Group title={days.length === 0 ? 'Not Cooked Yet' : `Cooked ${days.length === 1 ? 'Once' : `${days.length} Times`}`}
        footer="A planned meal counts once its day is over. If you ate something else that day, remove it here.">
        {days.slice(0, showAll ? undefined : FEW).map((d) => (
          <div key={d} className="flex min-h-11 items-center justify-between gap-4 pl-4">
            <span>{label(d)}</span>
            <button type="button" onClick={() => say(d, false)} aria-label={`Not cooked on ${label(d)}`} className="icon-btn text-secondary"><Icon name="x" className="size-4" /></button>
          </div>
        ))}
        {!showAll && days.length > FEW && (
          <button type="button" onClick={() => setShowAll(true)} className="flex min-h-11 w-full items-center px-4 text-tint">Show All</button>
        )}
        <div className="flex flex-wrap items-center gap-2 px-4 py-3">
          <input type="date" aria-label="Day you cooked it" value={day} max={now} onChange={(e) => setDay(e.target.value)} className="field w-auto rounded-full" />
          <button type="button" onClick={() => say(day, true)} disabled={!day || days.includes(day)} className="btn px-3 text-tint">We Cooked It</button>
        </div>
        {error && <p role="alert" className="px-4 py-3 text-subhead text-red">{error}</p>}
      </Group>
    </>
  )
}
