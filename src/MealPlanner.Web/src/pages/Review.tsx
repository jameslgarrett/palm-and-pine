import { useEffect, useState } from 'react'
import { Link } from 'react-router'
import { api, type Member, type Plan, type PlanEntry } from '../api'
import { Spinner } from '../Spinner'
import { FoodImage } from '../foodImage'
import { fmtMins, totalMins } from '../time'
import { RecipePickerModal } from '../RecipePickerModal'
import { PrintActions } from '../PrintActions'
import { bySlot } from '../slots'
import { dayLabel, weekRange } from '../dates'
import { Icon } from '../Icon'
import { Page, Placeholder } from '../ui'

// Review the weekly MEAL PLAN — per-day cards, who's away that day, propose swaps, send for review.
export default function Review() {
  const [plan, setPlan] = useState<Plan | undefined>()
  const [members, setMembers] = useState<Member[]>([])
  const [loading, setLoading] = useState(true)
  const [busy, setBusy] = useState(false)
  const [msg, setMsg] = useState('')
  const [swapEntry, setSwapEntry] = useState<PlanEntry | null>(null)

  function reload() {
    setLoading(true)
    Promise.all([
      api.currentPlan().then(setPlan).catch(() => setPlan(undefined)),
      api.members().then(setMembers).catch(() => setMembers([])),
    ]).finally(() => setLoading(false))
  }
  useEffect(reload, [])

  function flash(m: string) { setMsg(m); setTimeout(() => setMsg(''), 2500) }

  if (loading) return <Placeholder title="Meals">Loading…</Placeholder>
  if (!plan) return <Placeholder title="Meals">No plan to review.</Placeholder>

  async function doSwap(recipeId: string, name: string) {
    if (!plan || !swapEntry) return
    setSwapEntry(null)
    await api.swapEntry(plan.id, swapEntry.id, recipeId).catch(() => {})
    flash(`Swapped to ${name}`); reload()
  }
  async function sendToHousehold() {
    if (!plan) return
    setBusy(true)
    try { await api.submitReview(plan.id); flash('Sent to household for review'); reload() }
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
                  <FoodImage name={e.recipe?.name ?? ''} imageUrl={e.recipe?.imageUrl} className="size-14 shrink-0 rounded-xl" emojiClass="text-3xl" />
                  <div className="min-w-0 flex-1">
                    <div className="font-medium">{e.recipe?.name}</div>
                    <div className="text-footnote text-secondary">
                      {[e.slot, e.isLeftover ? 'Leftovers' : e.recipe && totalMins(e.recipe) > 0 && fmtMins(totalMins(e.recipe))].filter(Boolean).join(' · ')}
                    </div>
                  </div>
                  <button type="button" onClick={() => setSwapEntry(e)} aria-label={`Swap ${dayLabel(date)} ${e.slot.toLowerCase()}, ${e.recipe?.name ?? 'meal'}`}
                    className="btn bg-fill px-4 text-subhead text-tint print:hidden">Swap</button>
                </li>
              ))}
            </ul>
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

      <p role="status" className="text-center text-subhead text-green">{msg}</p>

      {swapEntry && (
        <RecipePickerModal
          title={`Swap ${swapEntry.slot.toLowerCase()} — replacing ${swapEntry.recipe?.name ?? 'this meal'}`}
          onPick={doSwap}
          onClose={() => setSwapEntry(null)}
        />
      )}
    </Page>
  )
}
