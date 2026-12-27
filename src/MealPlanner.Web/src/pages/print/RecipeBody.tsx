import { type DrinkPairing, type Ingredient, type Recipe } from '../../api'
import { KINDS } from '../../drinks'
import { nutritionText } from '../../nutrition'
import { fmtMins } from '../../time'
import { zoneLabel } from '../../zones'

// Full recipe rendered for print: title, prep/cook, grouped ingredients, numbered steps, and the drinks the household keeps with it.
// `alone`: it is the whole page, so its name is the page's heading and not one below it.
export function RecipeBody({ r, drinks = [], alone = false }: { r: Recipe; drinks?: DrinkPairing[]; alone?: boolean }) {
  const [Name, Part] = alone ? ['h1' as const, 'h2' as const] : ['h2' as const, 'h3' as const]
  const byCat = r.ingredients.reduce<Record<string, Ingredient[]>>((acc, i) => {
    ;(acc[i.category] ??= []).push(i)
    return acc
  }, {})
  const steps = [...r.steps].sort((a, b) => a.order - b.order)

  return (
    <section>
      <Name className="text-2xl font-bold">{r.name}</Name>
      <p className="mt-0.5 text-sm text-stone-600">
        {[r.prepMinutes > 0 && `${fmtMins(r.prepMinutes)} prep`, r.cookMinutes > 0 && `${fmtMins(r.cookMinutes)} cook`, r.defaultServings && `serves ${r.defaultServings}`, r.primaryProtein, r.isLowCarb && 'low-carb'].filter(Boolean).join(' · ')}
      </p>
      {r.nutrition && <p className="text-sm text-stone-600">{nutritionText(r.nutrition)}</p>}

      <Part className="font-semibold mt-4 mb-1 border-b border-stone-300 pb-1">Ingredients</Part>
      {Object.entries(byCat).map(([cat, items]) => (
        <div key={cat} className="mb-2">
          <div className="text-xs uppercase tracking-wide text-stone-500">{zoneLabel(cat)}</div>
          <ul className="list-disc ml-5">
            {items.map((i, n) => (
              <li key={n}>{i.amount ? `${i.amount} ` : ''}{i.name}{i.optional ? ' (optional)' : ''}</li>
            ))}
          </ul>
        </div>
      ))}

      <Part className="font-semibold mt-4 mb-1 border-b border-stone-300 pb-1">Steps</Part>
      <ol className="list-decimal ml-5 space-y-1">
        {steps.map((s, n) => (
          <li key={n}>{s.text}{s.timerMinutes ? <span className="text-stone-500"> ({s.timerMinutes} min)</span> : null}</li>
        ))}
      </ol>

      {r.notes && (
        <>
          <Part className="font-semibold mt-4 mb-1 border-b border-stone-300 pb-1">Notes</Part>
          <p className="whitespace-pre-line">{r.notes}</p>
        </>
      )}

      {drinks.length > 0 && (
        <>
          <Part className="font-semibold mt-4 mb-1 border-b border-stone-300 pb-1">To Drink</Part>
          <ul className="space-y-2">
            {drinks.map((d) => (
              <li key={d.id} className="break-inside-avoid">
                <div><span className="font-medium">{d.name}</span> <span className="text-sm text-stone-500">{KINDS[d.kind]}</span></div>
                {d.why && <div className="text-sm text-stone-600">{d.why}</div>}
                {d.ingredients.length > 1 && <div className="text-sm">{d.ingredients.join(', ')}</div>}
                {d.method && <div className="text-sm">{d.method}</div>}
              </li>
            ))}
          </ul>
        </>
      )}

      {r.sourceUrl && <div className="text-xs text-stone-500 mt-3">Source: {r.sourceUrl}</div>}
    </section>
  )
}
