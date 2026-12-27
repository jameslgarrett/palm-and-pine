import { useState } from 'react'
import { Icon } from './Icon'
import { ZONES, zoneLabel } from './zones'

/** The departments of a store in the order the household walks past them. One tap takes a department, the next one says where it goes. */
export function DepartmentOrder({ store, departments, onChange }: { store: string; departments: string[]; onChange: (departments: string[]) => void }) {
  const [moving, setMoving] = useState<string | null>(null)

  function tap(place: string) {
    if (moving === null || moving === place) return setMoving(moving ? null : place)
    const others = departments.filter((d) => d !== moving)
    others.splice(departments.indexOf(place), 0, moving)   // it takes that very place
    setMoving(null)
    onChange(others)
  }

  return (
    <details onToggle={() => setMoving(null)} className="group">
      <summary className="flex min-h-13 cursor-pointer list-none items-center justify-between gap-3 px-4 py-2 [&::-webkit-details-marker]:hidden">
        <span>Order of Departments
          <span className="block text-footnote text-secondary">{departments.slice(0, 3).map(zoneLabel).join(', ')} … {zoneLabel(departments[departments.length - 1])}</span>
        </span>
        <Icon name="down" className="size-4 text-secondary transition-transform group-open:rotate-180" />
      </summary>
      <div className="space-y-3 px-4 pb-4">
        <p aria-live="polite" className="text-footnote text-secondary">
          {moving ? `Now tap the place where ${zoneLabel(moving)} should be.` : 'The way you walk through this store. Tap a department to move it.'}
        </p>
        <ol aria-label={`Departments at ${store}`} className="divide-y divide-line overflow-hidden rounded-xl bg-fill">
          {departments.map((d, i) => (
            <li key={d}>
              <button type="button" onClick={() => tap(d)} aria-pressed={moving === d}
                aria-label={!moving ? `Move ${zoneLabel(d)}` : moving === d ? `Leave ${zoneLabel(d)} here` : `Put ${zoneLabel(moving)} at number ${i + 1}, where ${zoneLabel(d)} is`}
                className={`flex min-h-11 w-full items-center gap-3 px-3 text-left ${moving === d ? 'bg-tint-fill font-semibold text-white' : ''}`}>
                <span className={`w-6 text-right tabular-nums ${moving === d ? '' : 'text-secondary'}`}>{i + 1}</span>
                <span className="flex-1">{zoneLabel(d)}</span>
                <Icon name="upDown" className={`size-4 ${moving === d ? '' : 'text-secondary'}`} />
              </button>
            </li>
          ))}
        </ol>
        {departments.join() !== ZONES.join() && (
          <button type="button" onClick={() => { setMoving(null); onChange(ZONES) }} className="btn bg-fill">Use the Usual Order</button>
        )}
      </div>
    </details>
  )
}
