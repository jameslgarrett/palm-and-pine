import type { Nutrition } from './api'
import { known } from './nutrition'

/** What one serving has, however many are cooked. */
export function PerServing({ nutrition }: { nutrition: Nutrition }) {
  return (
    <section aria-label="Nutrition per serving" className="card px-4 py-3">
      <h3 className="text-footnote font-semibold text-secondary">Per Serving</h3>
      <dl className="mt-1 flex flex-wrap gap-x-6 gap-y-2">
        {known(nutrition).map(({ key, label, unit }) => (
          <div key={key} className="flex flex-col-reverse">
            <dt className="text-footnote text-secondary">{label}</dt>
            <dd className="text-title font-semibold">{nutrition[key]}{unit && <span className="text-subhead font-medium"> {unit}</span>}</dd>
          </div>
        ))}
      </dl>
    </section>
  )
}
