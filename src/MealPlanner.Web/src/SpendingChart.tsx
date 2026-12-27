import type { SpendingMonth } from './api'
import { parseIso } from './dates'
import { dollars, roundDollars } from './money'
import { storeColor } from './storeColors'

const HEIGHT = 160   // of the tallest month, in pixels

/** A column for each month, made up of its stores. A tap on one shows that month below. */
export function SpendingChart({ months, stores, chosen, onChoose }: { months: SpendingMonth[]; stores: string[]; chosen: string; onChoose: (month: string) => void }) {
  const most = Math.max(...months.map((m) => m.total), 1)
  const roomy = months.length <= 6
  return (
    <div role="group" aria-label="Spending by month" className="flex items-end">
      {months.map((m) => {
        const on = m.month === chosen
        const about = [`${name(m.month)}: ${dollars(m.total)}`, ...m.byStore.map((s) => `${s.store} ${dollars(s.total)}`)].join(', ')
        return (
          <button key={m.month} type="button" aria-pressed={on} aria-label={about} title={about} onClick={() => onChoose(m.month)}
            className={`group flex min-w-0 flex-1 flex-col items-center rounded-xl pt-2 pb-1.5 ${on ? 'bg-fill' : 'hover:bg-fill/50'}`}>
            <span className={`mb-1 text-caption whitespace-nowrap tabular-nums ${on ? 'font-semibold' : roomy ? 'text-secondary' : 'invisible'}`}>
              {m.total > 0 || on ? roundDollars(m.total) : '\u00a0'}
            </span>
            <span className={`flex flex-col-reverse gap-0.5 overflow-hidden rounded-t-sm ${roomy ? 'w-6' : 'w-4'}`} style={{ height: Math.round((HEIGHT * m.total) / most) }}>
              {stores.map((store) => m.byStore.find((s) => s.store === store)).filter((s) => s !== undefined)
                .map((s) => <span key={s.store} className={`min-h-px w-full ${storeColor(stores, s.store)}`} style={{ flex: `${s.total} 0 0px` }} />)}
            </span>
            <span className="h-px w-full bg-line" />
            <span className={`mt-1 text-footnote ${on ? 'font-semibold' : 'text-secondary'}`}>{parseIso(m.month).toLocaleDateString(undefined, { month: roomy ? 'short' : 'narrow' })}</span>
          </button>
        )
      })}
    </div>
  )
}

const name = (month: string) => parseIso(month).toLocaleDateString(undefined, { month: 'long', year: 'numeric' })
