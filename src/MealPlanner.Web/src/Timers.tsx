import { useEffect, useState } from 'react'
import { Icon } from './Icon'
import { fmtMins } from './time'
import { allowSound, keepScreenOn, ring, RINGS_FOR, type Timer } from './cookingTimers'

const HOUR = 60 * 60_000

/** The running timers, and the ones that are done until somebody stops them. They ring while this is on screen. */
export function Timers({ recipeId, timers, onStop }: { recipeId: string; timers: Timer[]; onStop: (timer: Timer) => void }) {
  const [now, setNow] = useState(() => Date.now())
  const any = timers.length > 0
  const ringing = timers.some((t) => t.ends <= now && now < t.ends + RINGS_FOR)
  const soon = timers.some((t) => t.ends - HOUR <= now && now < t.ends + RINGS_FOR)   // not all day, for a slow cooker

  useEffect(() => {
    if (!any) return
    const tick = setInterval(() => setNow(Date.now()), 250)
    addEventListener('click', allowSound)   // after loading the page anew, any tap will do
    return () => { clearInterval(tick); removeEventListener('click', allowSound) }
  }, [any])
  useEffect(() => {
    if (!ringing) return
    ring()
    const again = setInterval(ring, 2_000)
    return () => clearInterval(again)
  }, [ringing])
  useEffect(() => (soon ? keepScreenOn() : undefined), [soon])

  if (!any) return null
  return (
    <section aria-label="Timers" className="print:hidden">
      <ul className="card divide-y divide-line">
        {timers.map((t) => {
          const left = Math.min(t.ends - now, t.minutes * 60_000)
          const step = `Step ${t.step}${t.recipeId === recipeId ? '' : ` of ${t.recipe}`}`
          const ago = Math.floor(-left / 60_000)
          return (
            <li key={`${t.recipeId} ${t.step} ${t.minutes}`} className="flex min-h-14 items-center gap-3 py-1 pr-1.5 pl-4">
              <Icon name="timer" className={`size-5 shrink-0 ${left > 0 ? 'text-secondary' : 'text-orange'}`} />
              <span className="min-w-0 flex-1">
                <span className="block truncate">{step}</span>
                <span className="block text-footnote text-secondary">{fmtMins(t.minutes)}{ago > 0 && `, done ${fmtMins(ago)} ago`}</span>
              </span>
              {left > 0
                ? <span role="timer" className="text-title font-semibold tabular-nums">{clock(left)}</span>
                : <span role="alert" className="text-title font-semibold text-orange"><span className="sr-only">{step} is </span>Done</span>}
              <button type="button" onClick={() => onStop(t)} aria-label={`Stop the ${fmtMins(t.minutes)} timer of ${step.toLowerCase()}`} className="icon-btn"><Icon name="x" /></button>
            </li>
          )
        })}
      </ul>
      <p className="px-4 pt-2 text-footnote text-secondary">Rings while a recipe is open here and the screen is on.</p>
    </section>
  )
}

/** Like 4:05, or 1:04:05 for an hour and more. */
function clock(ms: number) {
  const s = Math.ceil(ms / 1000)
  const two = (n: number) => String(n).padStart(2, '0')
  return s < 3600 ? `${Math.floor(s / 60)}:${two(s % 60)}` : `${Math.floor(s / 3600)}:${two(Math.floor(s / 60) % 60)}:${two(s % 60)}`
}
