import { useEffect, useRef, useState } from 'react'
import { Link, useNavigate, useParams, useSearchParams } from 'react-router'
import { did } from '../analytics'
import { api, type Ingredient, type MealBatch, type Recipe } from '../api'
import { FoodImage } from '../foodImage'
import { scaleAmount, timesLabel } from '../scaleAmount'
import { fmtMins, timesIn } from '../time'
import { Timers } from '../Timers'
import { isSame, useTimers } from '../cookingTimers'
import { PrintActions } from '../PrintActions'
import { CookedDays } from '../CookedDays'
import { CookOnHomeView } from '../CookOnHomeView'
import { somebodyElse } from '../signedInAs'
import { NotForAtThisMeal } from '../NotFor'
import { ToDrink } from '../ToDrink'
import { Icon } from '../Icon'
import { nutritionText } from '../nutrition'
import { PerServing } from '../PerServing'
import { ifRefused } from '../offline'
import { Group, NoConnection, Note, Page, Placeholder, Segmented } from '../ui'
import { useTitle } from '../useTitle'
import { zoneLabel } from '../zones'
import { hostOf } from '../hostOf'

const AMOUNTS: Record<number, string> = { 0.5: 'half amounts', 1: 'normal amounts', 2: 'double amounts' }

export default function CookMode() {
  const { id } = useParams()
  const mealId = useSearchParams()[0].get('meal')   // the planned meal it was opened from
  const nav = useNavigate()
  const ingredientsRef = useRef<HTMLDivElement>(null)
  const [r, setR] = useState<Recipe | null>(null)
  const [problem, setProblem] = useState<'missing' | 'unreachable' | null>(null)
  const [tries, setTries] = useState(0)
  const [idx, setIdx] = useState(0) // 0 = overview; 1..N = steps
  const [batch, setBatch] = useState<MealBatch | null>(null)
  const [chosenScale, setScale] = useState<number | null>(null)
  const [jsonLd, setJsonLd] = useState('')
  const { timers, start, stop } = useTimers()
  useTitle(r?.name ?? 'Recipe')

  useEffect(() => {
    if (!id) return
    // The grocery list buys for the people who are home and for leftovers, so cook that much. For no meal, or one that is off the plan: as written.
    Promise.all([api.recipe(id).catch(ifRefused), mealId ? api.mealBatch(mealId).catch(ifRefused) : undefined]).then(
      ([recipe, amounts]) => { setR(recipe ?? null); setBatch(amounts ?? null); setProblem(recipe ? null : 'missing') },
      () => setProblem('unreachable'))
    // Recipe data for Safari's own cooking view on Apple HomeView; the page works the same without it.
    api.recipeJsonLd(id).then((d) => setJsonLd(JSON.stringify(d))).catch(() => setJsonLd(''))
  }, [id, mealId, tries])

  if (!r && problem === 'unreachable') return (
    <Page title="Recipe">
      <NoConnection onTryAgain={() => { setProblem(null); setTries((n) => n + 1) }}>Without one, only your grocery list works.</NoConnection>
    </Page>
  )
  if (problem) return <Placeholder title="Recipe">This recipe could not be opened. It may have been deleted.</Placeholder>
  if (!r) return <Note>Loading…</Note>

  const steps = [...r.steps].sort((a, b) => a.order - b.order)
  const byCategory = r.ingredients.reduce<Record<string, Ingredient[]>>((acc, i) => {
    ;(acc[i.category] ??= []).push(i)
    return acc
  }, {})
  const total = steps.length + 1
  const scale = chosenScale ?? batch?.times ?? 1
  const scales = [...new Set([0.5, 1, 2, batch?.times ?? 1])].sort((a, b) => a - b)
  const source = r.sourceUrl ? hostOf(r.sourceUrl) : ''
  const mins = r.prepMinutes + r.cookMinutes
  // Go back to the screen that opened the recipe; a recipe opened directly goes to This Week.
  const close = () => { if (window.history.state?.idx > 0) nav(-1); else nav('/') }

  const data = jsonLd && <script type="application/ld+json" dangerouslySetInnerHTML={{ __html: jsonLd.replace(/</g, '\\u003c') }} />
  // Printing wants the WHOLE recipe, not the single on-screen step.
  const paper = (
    <section className="hidden print:block">
      {r.nutrition && <p className="mb-2">{nutritionText(r.nutrition)}</p>}
      <h2 className="font-semibold mb-1">Ingredients</h2>
      {Object.entries(byCategory).map(([cat, items]) => (
        <div key={cat} className="mb-2">
          <div className="text-footnote text-secondary">{zoneLabel(cat)}</div>
          <ul className="list-disc ml-5">
            {items.map((i, n) => (
              <li key={n}>{i.amount ? `${i.amount} ` : ''}{i.name}{i.optional ? ' (optional)' : ''}</li>
            ))}
          </ul>
        </div>
      ))}
      <h2 className="font-semibold mt-3 mb-1">Steps</h2>
      <ol className="list-decimal ml-5 space-y-1">
        {steps.map((s, n) => (
          <li key={n}>{s.text}{s.timerMinutes ? ` (${s.timerMinutes} min)` : ''}</li>
        ))}
      </ol>
      {r.notes && <><h2 className="font-semibold mt-3 mb-1">Notes</h2><p className="whitespace-pre-line">{r.notes}</p></>}
    </section>
  )

  if (idx > 0) {
    const step = steps[idx - 1]
    const next = () => {
      if (idx < total - 1) { setIdx(idx + 1); return }
      did('dinner cooked')
      setIdx(0)
    }
    const times = step ? timesIn(step).map((minutes) => ({ recipeId: r.id, step: idx, minutes })).filter((t) => !timers.some((other) => isSame(t, other))) : []
    return (
      <>
        {data}
        <div className="flex min-h-[calc(100svh-8rem)] flex-col gap-4 pt-4 wide:min-h-0 wide:pt-20 short:min-h-[calc(100svh-1rem)] short:gap-2 short:pt-2 print:hidden">
          <div className="flex items-center gap-3">
            <button type="button" onClick={() => setIdx(0)} aria-label="Close steps" className="icon-btn bg-fill"><Icon name="x" /></button>
            <div className="min-w-0 flex-1">
              <h1 className="truncate font-semibold">{r.name}</h1>
              <p className="text-footnote text-secondary">Step {idx} of {steps.length}{scale !== 1 && <span className="text-orange"> · Cook {timesLabel(scale)} the amounts in the steps</span>}</p>
            </div>
          </div>
          <div className="h-1 overflow-hidden rounded-full bg-fill">
            <div className="h-full rounded-full bg-tint-fill transition-[width]" style={{ width: `${(idx / steps.length) * 100}%` }} />
          </div>
          <section aria-live="polite" className="flex-1 py-4 wide:min-h-72 short:py-1">
            <p className="text-[1.75rem] leading-snug font-semibold text-pretty short:text-[1.5rem]">{step?.text}</p>
            {times.length > 0 && (
              <div className="mt-4 flex flex-wrap gap-2">
                {times.map(({ minutes }) => (
                  <button key={minutes} type="button" onClick={() => start({ recipeId: r.id, recipe: r.name, step: idx, minutes })} className="btn bg-fill text-orange">
                    <Icon name="timer" />Start {fmtMins(minutes)} Timer
                  </button>
                ))}
              </div>
            )}
          </section>
          <Timers recipeId={r.id} timers={timers} onStop={stop} />
          <div className="grid grid-cols-2 gap-3">
            <button type="button" onClick={() => setIdx(idx - 1)} className="btn min-h-13 bg-fill">Back</button>
            <button type="button" onClick={next} className="btn min-h-13 bg-tint-fill text-white">{idx >= total - 1 ? 'Done' : 'Next'}</button>
          </div>
        </div>
        <h1 className="hidden text-title font-bold print:block">{r.name}</h1>
        {paper}
      </>
    )
  }

  return (
    <div className="space-y-6 short:space-y-4 wide:pt-20">
      {data}
      {/* Modeled on HomeView's own recipe screen: full photo, title at the bottom, two large buttons. */}
      <header className="relative -mx-4 h-[min(68svh,32rem)] overflow-hidden sm:mx-0 sm:mt-4 sm:rounded-[2rem] wide:mt-0 short:h-svh short:sm:mt-0 print:mx-0 print:h-64">
        <FoodImage recipe={r} className="h-full" emojiClass="text-[9rem]" />
        <div className="absolute inset-x-4 top-4 flex justify-between print:hidden">
          <button type="button" onClick={close} aria-label="Back" className="icon-btn glass-photo"><Icon name="left" /></button>
          <span className="flex gap-2">
            <Link to={`/recipes/edit/${r.id}`} aria-label="Edit recipe" title="Edit recipe" className="icon-btn glass-photo"><Icon name="edit" /></Link>
            <PrintActions printPath={`/print/recipe/${r.id}`} onPdf={() => api.recipePdf(r.id)} label="recipe" className="glass-photo" />
          </span>
        </div>
        <div className="photo-caption space-y-4 px-5 pb-5 short:space-y-3 short:pb-4">
          <div>
            <h1 className="text-large-title font-bold tracking-tight text-balance short:text-title">{r.name}</h1>
            <p className="text-subhead font-medium text-white/85">
              {[source, mins > 0 ? fmtMins(mins) : 'Quick', r.primaryProtein, r.isLowCarb && 'Low\u00a0Carb'].filter(Boolean).join(' • ')}
            </p>
          </div>
          <div className="grid grid-cols-2 gap-3 print:hidden">
            <button type="button" onClick={() => ingredientsRef.current?.scrollIntoView({ behavior: 'smooth' })} className="btn glass-photo min-h-13 px-3 whitespace-nowrap"><Icon name="list" />Ingredients</button>
            <button type="button" onClick={() => setIdx(1)} disabled={steps.length === 0} className="btn glass-photo min-h-13 px-3 whitespace-nowrap"><Icon name="flame" />Start Cooking</button>
          </div>
        </div>
      </header>

      <Timers recipeId={r.id} timers={timers} onStop={stop} />

      <div ref={ingredientsRef} className="scroll-mt-4 space-y-5 wide:scroll-mt-20 print:hidden">
        <div className="flex items-center justify-between gap-3">
          <h2 className="text-title font-bold">Ingredients</h2>
          <Segmented label="Amounts" value={scale} onChange={setScale}
            options={scales.map((s) => ({ value: s, label: timesLabel(s), name: `${timesLabel(s)}, ${AMOUNTS[s] ?? `${s} times the amounts`}` }))} />
        </div>
        {batch && <p className="text-subhead">{batch.about}.</p>}
        {batch && <NotForAtThisMeal warnings={batch.warnings} />}
        {(mins > 0 || r.defaultServings) && (
          <p className="text-subhead text-secondary">
            {[r.prepMinutes > 0 && `${fmtMins(r.prepMinutes)} prep`, r.cookMinutes > 0 && `${fmtMins(r.cookMinutes)} cook`,
              r.defaultServings && `Serves ${r.defaultServings * scale}`].filter(Boolean).join(' · ')}
            {scale !== 1 && <span className="text-orange"> · Amounts scaled {timesLabel(scale)}</span>}
          </p>
        )}
        {r.nutrition && <PerServing nutrition={r.nutrition} />}
        {Object.entries(byCategory).map(([cat, items]) => (
          <Group key={cat} title={zoneLabel(cat)}>
            <ul className="divide-y divide-line">
              {items.map((i, n) => (
                <li key={n} className="flex min-h-11 items-center justify-between gap-4 px-4 py-2">
                  <span>{i.name}{i.optional && <span className="text-secondary"> (optional)</span>}</span>
                  {i.amount && <span className="text-right text-secondary">{scaleAmount(i.amount, scale)}</span>}
                </li>
              ))}
            </ul>
          </Group>
        ))}
        {r.notes && <Group title="Notes"><p className="px-4 py-3 whitespace-pre-line">{r.notes}</p></Group>}
        {r.tags.length > 0 && (
          <ul aria-label="Tags" className="flex flex-wrap gap-2">
            {r.tags.map((t) => (
              <li key={t}><Link to={`/recipes?tag=${encodeURIComponent(t)}`} aria-label={`Recipes with the tag ${t}`} className="btn bg-fill px-4 text-footnote font-medium">{t}</Link></li>
            ))}
          </ul>
        )}
        {r.sourceUrl && (
          <a href={r.sourceUrl} target="_blank" rel="noreferrer" className="card flex min-h-12 items-center justify-between px-4 text-tint">
            View Original Recipe<Icon name="open" />
          </a>
        )}
        <ToDrink recipeId={r.id} recipeName={r.name} mealId={mealId} />
        <CookedDays recipeId={r.id} />
        {!somebodyElse && <CookOnHomeView recipeId={r.id} name={r.name} />}   {/* it shows the kitchen link */}
      </div>
      {paper}
    </div>
  )
}
