import { addDays, iso, nextWeek, parseIso, thisWeek } from './dates'
import { Icon } from './Icon'
import { Segmented } from './ui'

// Step through weeks, or jump to this one or the next.
export function WeekBar({ week, onChange }: { week: string; onChange: (week: string) => void }) {
  const step = (days: number) => onChange(iso(addDays(parseIso(week), days)))
  return (
    <div className="flex items-center justify-between gap-2 print:hidden">
      <button type="button" onClick={() => step(-7)} aria-label="Previous week" className="icon-btn bg-fill text-tint"><Icon name="left" /></button>
      <Segmented label="Week" value={week} onChange={onChange} className="max-w-80 flex-1"
        options={[{ value: thisWeek(), label: 'This Week' }, { value: nextWeek(), label: 'Next Week' }]} />
      <button type="button" onClick={() => step(7)} aria-label="Following week" className="icon-btn bg-fill text-tint"><Icon name="right" /></button>
    </div>
  )
}
