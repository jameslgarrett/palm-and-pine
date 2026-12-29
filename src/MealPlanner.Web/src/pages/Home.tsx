import { Fragment, useEffect, useState } from 'react'
import { Link, useSearchParams } from 'react-router'
import { api, HttpError, type DinnerToRate, type EarlierWeek, type FoodWarnings, type GuestsAtDinner, type Plan, type PlanEntry, type PlanRevision, type Verdict, type WeekNutrition } from '../api'
import { addDays, dayLabel, iso, nextWeek, parseIso, thisWeek, today, weekRange } from '../dates'
import { AverageDay, DayNutrition } from '../DayNutrition'
import { FoodImage } from '../foodImage'
import { HowWasIt } from '../HowWasIt'
import { ChangeDay } from '../ChangeDay'
import { EmptyWeek } from '../EmptyWeek'
import { fmtMins, totalMins } from '../time'
import { Icon } from '../Icon'
import { Spinner } from '../Spinner'
import { useGeneration } from '../useGeneration'
import { PrintActions } from '../PrintActions'
import { RepeatWeek } from '../RepeatWeek'
import { bySlot } from '../slots'
import { isUnreachable } from '../offline'
import { NotChecked, NotFor } from '../NotFor'
import { warningsFor } from '../foodWarnings'
import { NoConnection, Note, Page, Problem } from '../ui'
import { UseUp } from '../UseUp'
import { WeekBar } from '../WeekBar'

export default function Home() {
  const gen = useGeneration()
  const [sp] = useSearchParams()
  const [week, setWeek] = useState(() => sp.get('week') || thisWeek())
  const [plan, setPlan] = useState<Plan | undefined>()
  const [revisions, setRevisions] = useState<PlanRevision[]>([])
  const [company, setCompany] = useState<GuestsAtDinner[]>([])   // who comes for dinner this week
  const [warnings, setWarnings] = useState<FoodWarnings>()   // and who at the table can't eat a meal
  const [eaten, setEaten] = useState<DinnerToRate[]>([])   // the dinners to ask "How was it?" about
  const [nutrition, setNutrition] = useState<WeekNutrition>()   // what the meals of each day come to
  const [earlier, setEarlier] = useState<EarlierWeek[]>([])   // weeks to repeat, only while this one has no plan
  const [ownPlanRead, setOwnPlanRead] = useState(false)   // what somebody wrote about this week waits for them to check it
  const [repeating, setRepeating] = useState(false)
  const [changing, setChanging] = useState('')   // the day whose meals are being changed
  const [busy, setBusy] = useState(false)
  const [starting, setStarting] = useState(false)
  const [problem, setProblem] = useState<{ week: string; at: string; text: string } | null>(null)   // `at` is a day, or the button for the whole week
  const [feedback, setFeedback] = useState('')
  const [instructions, setInstructions] = useState('')
  const [pending, setPending] = useState<{ planId: string; text: string; sentAfter: number }>()   // the just-sent tweak, shown until its job is done

  // What the page should show: the chosen week, asked for again after a change and when a background job finishes
  // (the provider bumps completedAt).
  const [changes, setChanges] = useState(0)
  const wanted = `${week}/${changes}/${gen.completedAt}`
  const [loaded, setLoaded] = useState('')
  const [unreachable, setUnreachable] = useState(false)
  const loading = !loaded.startsWith(`${week}/`)   // true as soon as the week changes, so no button acts on another week's plan
  const reloading = loaded !== wanted   // the same week again: it stays where it is, and its buttons wait

  useEffect(() => {
    let ignore = false   // set when something else is wanted, so that a late answer doesn't replace it
    async function load() {
      let noAnswer = false
      const p = await api.planByWeek(week).catch((e) => { noAnswer = isUnreachable(e); return undefined })
      const r = p ? await api.planRevisions(p.id).catch(() => []) : []
      const e = p ? [] : await api.earlierWeeks(week).catch(() => [])
      const sunday = iso(addDays(parseIso(week), 6))
      const [g, w, h, n, own] = await Promise.all([api.guestsAtDinner(week, sunday).catch(() => []), p ? api.foodWarnings(week, sunday).catch(() => undefined) : undefined,
        p ? api.howWasIt(week, sunday).catch(() => []) : [], p ? api.planNutrition(p.id).catch(() => undefined) : undefined, api.ownPlan(week).catch(() => undefined)])
      if (ignore) return
      setPlan(p); setRevisions(r); setEarlier(e); setCompany(g); setWarnings(w); setEaten(h); setNutrition(n); setOwnPlanRead(!!own?.preview); setUnreachable(noAnswer); setLoaded(wanted)   // together, so the page never mixes two weeks
    }
    load()
    return () => { ignore = true }
  }, [week, wanted])

  /** Sends a change. When that fails, the page says so where the button is, and what was typed stays. */
  async function attempt(at: string, send: () => Promise<unknown>, failed: string) {
    setProblem(null)
    try { await send() }
    catch (e) {
      const claudeIsBusy = e instanceof HttpError && e.status === 409   // somebody else in the household asked for something first
      setProblem({ week, at, text: `${claudeIsBusy ? 'Claude was busy with another plan, so this was not sent.' : failed} Please try again.` })
      if (claudeIsBusy) gen.begin('Claude is busy with another plan…', () => {})
      else if (!isUnreachable(e)) setChanges((n) => n + 1)   // somebody else may have planned the week again
    }
  }
  const problemAt = (at: string) => problem?.week === week && problem.at === at ? problem.text : ''

  async function generate() {
    setStarting(true)
    await attempt('plan', async () => {
      await api.generate(week, instructions || undefined)
      setInstructions('')
      gen.begin('Planning your week…', () => setInstructions((typed) => typed || instructions), true)
    }, 'Could not start planning.')
    setStarting(false)
  }
  async function refine() {
    if (!plan || !feedback.trim()) return
    setBusy(true)
    const msg = feedback.trim()
    await attempt('tweak', async () => {
      await api.refine(plan.id, msg)
      setPending({ planId: plan.id, text: msg, sentAfter: gen.completedAt }); setFeedback('')
      gen.begin('Updating your plan…', () => setFeedback((typed) => typed || msg))
    }, 'Your tweak was not sent.')
    setBusy(false)
  }
  async function remove() {
    if (!plan || !confirm('Delete this week and start over?')) return
    setBusy(true)
    await attempt('delete', async () => { await api.deletePlan(plan.id); setChanges((n) => n + 1) }, 'Could not delete this week.')
    setBusy(false)
  }
  async function toggleDiningOut(date: string, on: boolean) {
    if (!plan) return
    if (on && !confirm('Mark this day as dining out? Its planned meal will be removed.')) return
    setBusy(true)
    await attempt(date, async () => { await api.markDiningOut(plan.id, date, on); setChanges((n) => n + 1) },
      on ? 'Could not mark this day as dining out.' : 'This day is still marked as dining out.')
    setBusy(false)
  }

  const updating = plan && pending?.planId === plan.id && pending.sentAfter === gen.completedAt && pending.text
  const working = starting || gen.active
  const workLabel = gen.active ? 'Working…' : 'Starting…'
  const title = week === thisWeek() ? 'This Week' : week === nextWeek() ? 'Next Week' : `Week of ${weekRange(week).split(' – ')[0]}`

  return (
    <Page title={title} subtitle={weekRange(week)}
      actions={!reloading && plan && <PrintActions printPath={`/print/plan/${plan.id}`} onPdf={() => api.planPdf(plan.id)} label="meal plan" />}>
      <WeekBar week={week} onChange={setWeek} />

      {!loading && ownPlanRead && (
        <div className="card flex items-center gap-3 p-4 print:hidden">
          <p className="min-w-0 flex-1 text-subhead">The plan you wrote for this week is ready to check. Nothing changes until you save it.</p>
          <Link to={`/own-plan?week=${week}`} className="btn shrink-0 bg-tint-fill text-white">Check It</Link>
        </div>
      )}

      {loading ? (
        <Note>Loading…</Note>
      ) : unreachable ? (
        <NoConnection onTryAgain={() => setChanges((n) => n + 1)}>Without one, only your grocery list works.</NoConnection>
      ) : !plan ? (
        <div className="card space-y-4 p-6 text-center">
          <EmptyWeek />
          {company.length > 0 && (
            <Link to="/guests" className="flex items-center justify-center gap-2 text-subhead text-tint">
              <Icon name="people" />
              <span>Guests for dinner: {company.map((c) => `${parseIso(c.date).toLocaleDateString(undefined, { weekday: 'long' })} (${c.names.join(', ')})`).join(', ')}</span>
            </Link>
          )}
          <textarea aria-label="Last-minute instructions" value={instructions} onChange={(e) => setInstructions(e.target.value)} rows={2}
            placeholder="Anything to know? Fish on Friday, something for the grill…" className="field text-left" />
          <div className="flex flex-col gap-2 sm:flex-row sm:flex-wrap sm:justify-center">
            <button type="button" onClick={generate} disabled={working} className="btn bg-tint-fill text-white">
              {working ? <><Spinner />{workLabel}</> : <><Icon name="sparkle" />Plan This Week for Me</>}
            </button>
            <Link to={`/pick?week=${week}`} className="btn bg-fill">Pick Meals Myself</Link>
            <Link to={`/own-plan?week=${week}`} className="btn bg-fill">Enter Your Own Plan</Link>
            {earlier.length > 0 && (
              <button type="button" onClick={() => setRepeating(true)} disabled={working} className="btn bg-fill">Repeat an Earlier Week</button>
            )}
          </div>
          <Problem>{problemAt('plan')}</Problem>
        </div>
      ) : (
        <>
          <div>
            <PlanSummary plan={plan} />
            <AverageDay week={nutrition} />
          </div>
          {!warnings && <NotChecked />}
          <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
            {Array.from({ length: 7 }, (_, i) => iso(addDays(parseIso(week), i))).map((date) => (
              <DayCard key={date} date={date} entries={plan.entries.filter((e) => e.date === date)} busy={busy || reloading} working={gen.active}
                guests={company.find((c) => c.date === date)?.names ?? []}
                warnings={warnings} problem={problemAt(date)} nutrition={nutrition} eaten={eaten} onSaid={(recipeId, said) => setEaten((all) => all.map((d) => d.recipeId === recipeId ? { ...d, said } : d))}
                diningOut={(plan.diningOutDates ?? []).includes(date)} onDiningOut={(on) => toggleDiningOut(date, on)} onChange={() => setChanging(date)} />
            ))}
          </div>

          <div className="card space-y-3 p-4 print:hidden">
            <label htmlFor="tweak" className="block font-semibold">Tweak This Plan</label>

            {(revisions.length > 0 || updating) && (
              <div className="max-h-72 space-y-2 overflow-y-auto pr-1 text-subhead">
                {revisions.map((rv, i) => (
                  <div key={i} className="space-y-2">
                    <Bubble mine>{rv.feedback}</Bubble>
                    <Bubble><span className="text-secondary">Updated: </span>{rv.summary}</Bubble>
                  </div>
                ))}
                {updating && (
                  <>
                    <Bubble mine>{updating}</Bubble>
                    <Bubble><span className="inline-flex items-center gap-2 text-secondary"><Spinner /> Updating…</span></Bubble>
                  </>
                )}
              </div>
            )}

            <div className="flex gap-2">
              <input id="tweak" value={feedback} onChange={(e) => setFeedback(e.target.value)}
                onKeyDown={(e) => { if (e.key === 'Enter' && !e.shiftKey) { e.preventDefault(); refine() } }}
                disabled={busy || gen.active} placeholder="Swap Tuesday for chicken…" className="field min-w-0 flex-1 rounded-full" />
              <button type="button" onClick={refine} disabled={busy || gen.active || !feedback.trim()} aria-label={busy || gen.active ? 'Working' : 'Send'}
                className="icon-btn bg-tint-fill text-white">
                {busy || gen.active ? <Spinner /> : <Icon name="arrowUp" />}
              </button>
            </div>
            <Problem>{problemAt('tweak')}</Problem>
          </div>

          <div className="card divide-y divide-line overflow-hidden print:hidden">
            <details className="group px-4">
              <summary className="flex min-h-12 list-none items-center justify-between [&::-webkit-details-marker]:hidden">
                Re-plan This Week from Scratch<Icon name="down" className="size-5 text-secondary group-open:rotate-180" />
              </summary>
              <div className="space-y-3 pb-4">
                <textarea aria-label="Last-minute instructions" value={instructions} onChange={(e) => setInstructions(e.target.value)} rows={2}
                  placeholder="Last-minute instructions (optional)" className="field" />
                <button type="button" onClick={generate} disabled={working} className="btn w-full bg-fill">
                  {working ? <><Spinner />{workLabel}</> : 'Re-plan'}
                </button>
                <Problem>{problemAt('plan')}</Problem>
              </div>
            </details>
            <Link to={`/own-plan?week=${week}`} className="flex min-h-12 items-center justify-between px-4">
              Replace with Your Own Plan<Icon name="right" className="size-5 text-secondary" />
            </Link>
            <button type="button" onClick={remove} disabled={busy || reloading || gen.active} className="block min-h-12 w-full px-4 text-left text-red disabled:opacity-40">
              Delete Week &amp; Start Over
            </button>
            <Problem className="px-4 py-3">{problemAt('delete')}</Problem>
          </div>
        </>
      )}

      <UseUp plans={loaded} />

      {changing && plan && !loading && (
        <ChangeDay key={changing} plan={plan} date={changing} onClose={() => setChanging('')} onDone={() => { setChanging(''); setChanges((n) => n + 1) }} />
      )}

      {repeating && (
        <RepeatWeek week={week} weeks={earlier} onTaken={() => setChanges((n) => n + 1)} onClose={() => setRepeating(false)}
          onDone={() => { setRepeating(false); setChanges((n) => n + 1) }} />
      )}
    </Page>
  )
}

function PlanSummary({ plan }: { plan: Plan }) {
  const dinners = plan.entries.filter((e) => e.slot === 'Dinner')
  const easy = dinners.filter((e) => e.isEasyNight).length
  const prep = dinners.reduce((s, e) => s + (e.isLeftover ? 0 : e.recipe?.prepMinutes ?? 0), 0)
  const out = (plan.diningOutDates ?? []).length
  return (
    <p className="px-1 text-subhead text-secondary">
      {dinners.length} dinner{dinners.length !== 1 ? 's' : ''}{out > 0 ? ` · ${out} dining out` : ''}
      {easy > 0 ? ` · ${easy} easy night${easy !== 1 ? 's' : ''}` : ''}
      {prep > 0 ? ` · ~${prep} min prep` : ''}
    </p>
  )
}

// Messages-style bubble: yours on the right in blue, replies on the left in gray.
function Bubble({ mine = false, children }: { mine?: boolean; children: React.ReactNode }) {
  return (
    <div className={`flex ${mine ? 'justify-end' : 'justify-start'}`}>
      <div className={`max-w-[85%] rounded-[1.25rem] px-3.5 py-2 ${mine ? 'rounded-br-md bg-tint-fill text-white' : 'rounded-bl-md bg-fill'}`}>{children}</div>
    </div>
  )
}

function entryMeta(e: PlanEntry) {
  return [e.slot === 'Dinner' && e.isEasyNight && 'Easy night', e.isLeftover ? 'Leftovers' : e.recipe && totalMins(e.recipe) > 0 && fmtMins(totalMins(e.recipe))].filter(Boolean).join(' · ')
}

function DayCard({ date, entries, guests, warnings, nutrition, eaten, problem, diningOut, busy, working, onSaid, onDiningOut, onChange }: {
  date: string; entries: PlanEntry[]; guests: string[]; warnings?: FoodWarnings; nutrition?: WeekNutrition; eaten: DinnerToRate[]; problem: string; diningOut: boolean; busy: boolean; working: boolean
  onSaid: (recipeId: string, said: Verdict | null) => void; onDiningOut: (on: boolean) => void; onChange: () => void
}) {
  const label = dayLabel(date)
  const isToday = date === today()
  const meals = diningOut ? [] : [...entries].sort(bySlot)
  const dinner = meals.find((e) => e.slot === 'Dinner') ?? meals[0]
  const others = meals.filter((e) => e !== dinner)
  const notFor = (e: PlanEntry) => <NotFor warnings={warningsFor(warnings, e.recipeId, date, e.slot)} />
  const ask = (e: PlanEntry) => {
    const rated = eaten.find((d) => d.mealId === e.id)
    return rated && <HowWasIt recipeId={e.recipeId} name={e.recipe?.name ?? 'dinner'} said={rated.said} onSaid={(said) => onSaid(e.recipeId, said)} />
  }
  const dinnerIsNotFor = dinner && warningsFor(warnings, dinner.recipeId, date, dinner.slot).some((w) => w.cantEat)

  return (
    <article className="card flex flex-col divide-y divide-line overflow-hidden">
      {dinner ? (
        <Link to={`/cook/${dinner.recipeId}?meal=${dinner.id}`} className="relative block min-h-48 flex-1">
          <FoodImage recipe={dinner.recipe} className="absolute inset-0" emojiClass="text-7xl" />
          <span className="glass-photo absolute top-3 left-3 rounded-full px-3 py-1 text-footnote font-semibold">{isToday ? 'Today' : label}</span>
          <span className="photo-caption block">
            <span className="block text-title font-bold text-balance">{dinner.recipe?.name}</span>
            <span className="block text-footnote font-medium text-white/85">{[dinner.slot, entryMeta(dinner)].filter(Boolean).join(' · ')}</span>
          </span>
        </Link>
      ) : (
        <div className="flex min-h-28 flex-1 flex-col justify-between p-4">
          <span className="text-footnote font-semibold text-secondary">{isToday ? 'Today' : label}</span>
          <span className="flex items-center gap-2 text-title font-bold">
            {diningOut ? <><Icon name="fork" className="size-6 text-orange" />Dining Out</> : <span className="text-secondary">No Meal Planned</span>}
          </span>
        </div>
      )}
      {guests.length > 0 && (
        <Link to="/guests" className="flex min-h-11 items-center gap-2 px-4 py-2 text-subhead">
          <Icon name="people" className="size-5 text-tint" />
          <span className="min-w-0 flex-1">{guests.length === 1 ? 'Guest' : 'Guests'} for dinner: {guests.join(', ')}</span>
        </Link>
      )}
      {dinnerIsNotFor && <div className="px-4 py-2.5">{notFor(dinner)}</div>}
      {dinner && ask(dinner)}
      {others.map((e) => (
        <Fragment key={e.id}>
          <Link to={`/cook/${e.recipeId}?meal=${e.id}`} className="flex min-h-12 items-center gap-3 px-4 py-2">
            <span className="min-w-0 flex-1">
              <span className="block text-subhead font-medium">{e.recipe?.name}</span>
              <span className="block text-footnote text-secondary">{[e.slot, entryMeta(e)].filter(Boolean).join(' · ')}</span>
              {notFor(e)}
            </span>
            <Icon name="right" className="size-4 text-secondary" />
          </Link>
          {ask(e)}
        </Fragment>
      ))}
      {!diningOut && <DayNutrition week={nutrition} date={date} />}
      <div className="flex divide-x divide-line text-subhead print:hidden">
        {!diningOut && (
          <button type="button" onClick={onChange} disabled={busy || working /* a tweak replaces all meals when it is done */} aria-label={`${meals.length > 0 ? 'Change Meals' : 'Add a Meal'}, ${label}`}
            className="min-h-11 flex-1 px-4 text-left text-tint disabled:opacity-40">
            {meals.length > 0 ? 'Change Meals' : 'Add a Meal'}
          </button>
        )}
        <button type="button" onClick={() => onDiningOut(!diningOut)} disabled={busy} aria-label={`${diningOut ? 'Plan This Day Instead' : 'Mark as Dining Out'}, ${label}`}
          className="min-h-11 flex-1 px-4 text-left text-tint disabled:opacity-40">
          {diningOut ? 'Plan This Day Instead' : 'Mark as Dining Out'}
        </button>
      </div>
      <Problem className="px-4 py-3">{problem}</Problem>
    </article>
  )
}
