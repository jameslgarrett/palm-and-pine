import type { FoodWarning } from './api'
import { inShort } from './foodWarnings'
import { Icon } from './Icon'

/** Who can't eat a meal, and with `dislikesToo` also who won't like it. Nothing when everyone can. */
export function NotFor({ warnings, dislikesToo = false, className = '' }: { warnings: FoodWarning[]; dislikesToo?: boolean; className?: string }) {
  const shown = warnings.filter((w) => w.cantEat || dislikesToo)
  if (shown.length === 0) return null
  return (
    <span className={`block text-footnote ${className}`}>
      {shown.map((w, i) => (
        <span key={i} className={`block ${w.cantEat ? 'font-medium text-orange' : 'text-secondary'}`}>
          {w.cantEat && <Icon name="alert" className="mr-1 inline size-4 align-[-0.2em]" />}
          {!w.who ? 'You avoid' : w.cantEat ? `Not for ${w.who}` : `${w.who} doesn’t like`}: {inShort(w.foods)}
        </span>
      ))}
    </span>
  )
}

/** Without this, no warning would look as if everyone can eat everything. */
export function NotChecked() {
  return <p className="text-footnote text-orange">Could not check who can’t eat what. Reload this page to try again.</p>
}

/** `NotFor` on the recipe of a planned meal, with the reason, for whoever cooks it. */
export function NotForAtThisMeal({ warnings }: { warnings: FoodWarning[] }) {
  if (warnings.length === 0) return null
  return (
    <section aria-label="Who this meal is not for" className="card space-y-2 p-4">
      {warnings.map((w, i) => (
        <p key={i} className={w.cantEat ? 'text-orange' : 'text-secondary'}>
          <span className="font-semibold">{!w.who ? 'You avoid' : w.cantEat ? `Not for ${w.who}` : `${w.who} doesn’t like`}: {w.foods.join(', ')}</span>
          <span className="block text-footnote">{w.who ? 'Their list says' : 'Your household settings say'} {w.because.map((b) => `“${b}”`).join(', ')}</span>
        </p>
      ))}
      {warnings.some((w) => w.cantEat) && <p className="text-footnote text-secondary">This goes by the names of the ingredients. With an allergy, always read the labels too.</p>}
    </section>
  )
}
