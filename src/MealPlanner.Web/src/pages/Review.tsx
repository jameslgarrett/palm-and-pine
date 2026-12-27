import { useCallback, useEffect, useState } from 'react'
import { Link } from 'react-router'
import { api, type FoodWarnings, type Member, type Plan, type PlanEntry } from '../api'
import { Spinner } from '../Spinner'
import { FoodImage } from '../foodImage'
import { fmtMins, totalMins } from '../time'
import { RecipePickerModal } from '../RecipePickerModal'
import { PrintActions } from '../PrintActions'
import { bySlot } from '../slots'
import { addDays, dayLabel, iso, parseIso, weekRange } from '../dates'
import { Icon } from '../Icon'
import { ifRefused } from '../offline'
import { NotChecked, NotFor } from '../NotFor'
import { warningsFor } from '../foodWarnings'
import { NoConnection, Page, Placeholder } from '../ui'
import { useAnswer } from '../useAnswer'

// Review the weekly MEAL PLAN — per-day cards, who's away that day, propose swaps, send for review.
export default function Review() {
  const [loaded, show] = useAnswer<{ plan?: Plan; members: Member[]; warnings?: FoodWarnings } | null>(null)
  const [busy, setBusy] = useState(false)
  const [msg, setMsg] = useState('')
  const [problem, setProblem] = useState<{ at: string; text: string } | null>(null)   // `at` is a day, or the button that sends the plan
  const [unreachable, setUnreachable] = useState(false)
  const [swapEntry, setSwapEntry] = useState<PlanEntry | null>(null)

  // Without an answer, a plan that is on screen stays.
  const load = useCallback(() => show(
    Promise.all([api.currentPlan().catch(ifRefused), api.members()]).then(async ([plan, members]) =>
      ({ plan, members, warnings: plan && await api.foodWarnings(plan.weekStart, iso(addDays(parseIso(plan.weekStart), 6))).catch(() => undefined) })),
  ).catch(() => setUnreachable(true)), [show])
  useEffect(() => { load() }, [load])

  function flash(m: string) { setMsg(m); setTimeout(() => setMsg(''), 2500) }

  if (!loaded && unreachable) return (
    <Page title="Meals">
      <NoConnection onTryAgain={() => { setUnreachable(false); load() }}>Without one, only your grocery list works.</NoConnection>
    </Page>
  )
  if (!loaded) return <Placeholder title="Meals">Loading…</Placeholder>
  const { plan, members, warnings } = loaded
  if (!plan) return <Placeholder title="Meals">No plan to review.</Placeholder>

  async function doSwap(recipeId: string, name: string) {
    if (!plan || !swapEntry) return
    setSwapEntry(null); setProblem(null)
    try { await api.swapEntry(plan.id, swapEntry.id, recipeId); flash(`Swapped to ${name}`) }
    catch { setProblem({ at: swapEntry.date, text: `Could not swap in ${name}. Please try again.` }) }
    load()   // after a failure too: somebody else may have changed the week
  }
  async function sendToHousehold() {
    if (!plan) return
    setBusy(true); setProblem(null)
    try { await api.submitReview(plan.id); flash('Sent to household for review'); await load() }
    catch { setProblem({ at: 'send', text: 'Could not send the plan. Please try again.' }) }
    finally { setBusy(false) }
  }

  const awayOn = (date: string) => members.filter((m) => m.awayDays.includes(date)).map((m) => m.name)

  const byDate = plan.entries.reduce<Record<string, PlanEntry[]>>((acc, e) => {
    (acc[e.date] ??= []).push(e); return acc
  }, {})
  const dates = Object.keys(byDate).sort((a, b) => a.localeCompare(b))

  return (
    <Page title="Meals" subtitle={`${weekRange(plan.weekStart)} · ${plan.status === 'InReview' ? 'In Review' : plan.status}`}
      actions={<PrintActions printPath={`/print/plan/${plan.id}`} onPdf={() => api.menuPdf(plan.id)} label="menu" />}>
      {!warnings && <NotChecked />}
      {dates.map((date) => {
        const away = awayOn(date)
        return (
          <section key={date} className="space-y-2">
            <div className="flex items-baseline justify-between gap-3 px-4 text-subhead">
              <h2 className="font-semibold">{dayLabel(date)}</h2>
              {away.length > 0
                ? <span className="flex items-center gap-1 text-footnote text-orange"><Icon name="suitcase" className="size-4" />Away: {away.join(', ')}</span>
                : <span className="text-footnote text-secondary">Everyone home</span>}
            </div>
            <ul className="card divide-y divide-line overflow-hidden">
              {byDate[date].sort(bySlot).map((e) => (
                <li key={e.id} className="flex items-center gap-3 px-4 py-2.5">
                  <FoodImage recipe={e.recipe} className="size-14 shrink-0 rounded-xl" emojiClass="text-3xl" />
                  <div className="min-w-0 flex-1">
                    <div className="font-medium">{e.recipe?.name}</div>
                    <div className="text-footnote text-secondary">
                      {[e.slot, e.isLeftover ? 'Leftovers' : e.recipe && totalMins(e.recipe) > 0 && fmtMins(totalMins(e.recipe))].filter(Boolean).join(' · ')}
                    </div>
                    <NotFor warnings={warningsFor(warnings, e.recipeId, e.date, e.slot)} dislikesToo />
                  </div>
                  <button type="button" onClick={() => setSwapEntry(e)} aria-label={`Swap ${dayLabel(date)} ${e.slot.toLowerCase()}, ${e.recipe?.name ?? 'meal'}`}
                    className="btn bg-fill px-4 text-subhead text-tint print:hidden">Swap</button>
                </li>
              ))}
            </ul>
            {problem?.at === date && <p role="alert" className="px-4 text-subhead text-red">{problem.text}</p>}
          </section>
        )
      })}

      <Link to="/groceries" className="card flex min-h-12 items-center justify-between px-4 print:hidden">
        Grocery List<Icon name="right" className="size-4 text-secondary" />
      </Link>

      {plan.status === 'Draft' && (
        <button type="button" onClick={sendToHousehold} disabled={busy} className="btn min-h-13 w-full bg-tint-fill text-white print:hidden">
          {busy && <Spinner />}Send to Household for Review
        </button>
      )}
      {problem?.at === 'send' && <p role="alert" className="text-center text-subhead text-red">{problem.text}</p>}

      <p role="status" className="text-center text-subhead text-green">{msg}</p>

      {swapEntry && (
        <RecipePickerModal
          title={`Swap ${swapEntry.slot.toLowerCase()} — replacing ${swapEntry.recipe?.name ?? 'this meal'}`}
          meal={swapEntry}
          onPick={doSwap}
          onClose={() => setSwapEntry(null)}
        />
      )}
    </Page>
  )
}
