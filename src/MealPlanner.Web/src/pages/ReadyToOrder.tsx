import { useEffect, useRef, useState } from 'react'
import { Link, useSearchParams } from 'react-router'
import { api, type OrderRun, type Plan, type ShoppingItem, type ShoppingList } from '../api'
import { Spinner } from '../Spinner'
import { daysUntil, weekRange } from '../dates'
import { Icon } from '../Icon'
import { dollars } from '../money'
import { ifRefused, isUnreachable } from '../offline'
import { Group, NoConnection, Note, Page, Placeholder } from '../ui'
import { zoneLabel } from '../zones'

/** Somebody checked an item, or unchecked it. */
type Tap = { have: boolean }

/** The same list, with each item as `change` makes it. */
const eachItem = (list: ShoppingList, change: (item: ShoppingItem) => ShoppingItem): ShoppingList => ({
  ...list, grouped: list.grouped.map((s) => ({ ...s, categories: s.categories.map((c) => ({ ...c, items: c.items.map(change) })) })),
})

// Ready to order: check off what's already at home, then launch the audited order run.
// Shows the latest planned week, or the week Groceries was showing (?week=).
export default function ReadyToOrder() {
  const [sp] = useSearchParams()
  const week = sp.get('week')
  const [plan, setPlan] = useState<Plan | undefined>()
  const [saved, setSaved] = useState<ShoppingList | undefined>()   // the list as the server has it
  const [taps, setTaps] = useState<Record<string, Tap | 'failed' | undefined>>({})   // what isn't saved yet, or could not be, per item
  const saving = useRef<Record<string, Promise<void>>>({})   // per item one after another, so the last tap is the last one the server hears
  const [run, setRun] = useState<OrderRun | undefined>()
  const [loading, setLoading] = useState(true)
  const [unreachable, setUnreachable] = useState(false)
  const [tries, setTries] = useState(0)
  const [ordering, setOrdering] = useState(false)
  const [msg, setMsg] = useState('')
  const [left, setLeft] = useState<number | null>(null)   // of the budget, when there is one

  useEffect(() => { api.spending().then((s) => setLeft(s.left)).catch(() => {}) }, [])

  // The plan on screen. An order that finishes after another week was opened is ignored.
  const shownPlan = useRef<string>(undefined)

  useEffect(() => {
    let ignore = false   // set when another week is opened, so that a late answer doesn't replace it
    async function loadAll() {
      setLoading(true); setUnreachable(false)
      try {
        const p = await (week ? api.planByWeek(week) : api.currentPlan()).catch(ifRefused)
        if (ignore) return
        shownPlan.current = p?.id
        setPlan(p)
        if (p) {
          const [l, r] = await Promise.all([
            api.shoppingList(p.id).catch(ifRefused),
            api.orderRun(p.id).catch(() => undefined),
          ])
          if (ignore) return
          setSaved(l); setRun(r)
        }
      } catch {
        if (!ignore) setUnreachable(true)
      } finally { if (!ignore) setLoading(false) }
    }
    loadAll()
    return () => { ignore = true; shownPlan.current = undefined }
  }, [week, tries])

  function flash(m: string) { setMsg(m); setTimeout(() => setMsg(''), 3000) }

  /** The check mark changes at once. When it can't be saved, it goes back to what the server has. */
  function toggle(lineId: string, have: boolean) {
    if (!plan) return
    const planId = plan.id
    const tap: Tap = { have }
    const settle = (how?: 'failed') => setTaps((t) => (t[lineId] === tap ? { ...t, [lineId]: how } : t))   // unless it was tapped again since
    setTaps((t) => ({ ...t, [lineId]: tap }))
    saving.current[lineId] = (saving.current[lineId] ?? Promise.resolve()).then(() => api.setHave(planId, lineId, have)).then(
      () => { setSaved((l) => l && eachItem(l, (i) => (i.id === lineId ? { ...i, alreadyHave: have } : i))); settle() },
      async (e) => {
        settle('failed')
        if (isUnreachable(e)) return
        const now = await api.shoppingList(planId).catch(() => undefined)   // somebody else may have taken it off the list
        if (now && shownPlan.current === planId) setSaved(now)
      },
    )
  }

  async function startOrder() {
    if (!plan) return
    setOrdering(true); setMsg('')
    try {
      await api.startOrder(plan.id)
      const finished = await api.orderRun(plan.id)
      if (shownPlan.current !== plan.id) return
      setRun(finished)
      flash('Order run complete — see the audit trail below.')
    } catch {
      if (shownPlan.current === plan.id) flash('Could not start the order.')
    } finally { setOrdering(false) }
  }

  if (loading) return <Placeholder title="Order">Loading…</Placeholder>
  if (unreachable) return (
    <Page title="Order">
      <NoConnection onTryAgain={() => setTries((n) => n + 1)}>Without one, only your grocery list works.</NoConnection>
    </Page>
  )
  if (!plan) return <Placeholder title="Order">No plan yet. Plan a week first.</Placeholder>

  const list = saved && eachItem(saved, (i) => {
    const tap = taps[i.id]
    return tap && tap !== 'failed' ? { ...i, alreadyHave: tap.have } : i
  })
  const allItems = list?.grouped.flatMap((s) => s.categories.flatMap((c) => c.items)) ?? []
  const toBuy = allItems.filter((i) => !i.alreadyHave).length
  const have = allItems.length - toBuy
  // Only order ~1 week out — buying further ahead causes food waste.
  const daysOut = daysUntil(plan.weekStart)
  const orderable = daysOut <= 8

  return (
    <Page title="Order" subtitle={weekRange(plan.weekStart)}>
      {!list || allItems.length === 0 ? (
        <Note>No shopping list yet. Review the grocery list first.</Note>
      ) : (
        <>
          <div className="space-y-1 px-1 text-subhead text-secondary">
            <p>Check off what you already have. The rest gets ordered.{have > 0 && ' Pantry staples are checked for you, so uncheck any you’re out of.'}</p>
            <p>
              {toBuy} to order · {have} already have
              {list.grouped.map((s) => ({ store: s.store, n: s.categories.flatMap((c) => c.items).filter((i) => !i.alreadyHave).length }))
                .filter((s) => s.n > 0).map((s) => ` · ${s.store}: ${s.n}`)}
            </p>
          </div>

          {list.grouped.map((store) => (
            <section key={store.store} className="space-y-4">
              <h2 className="px-1 text-title font-bold">{store.store}</h2>
              {store.categories.map((cat) => (
                <Group key={cat.category} title={zoneLabel(cat.category)}>
                  <ul className="divide-y divide-line">
                    {cat.items.map((it) => (
                      <li key={it.id}>
                        <label className={`flex min-h-12 cursor-pointer items-center gap-3 px-4 py-2 ${it.alreadyHave ? 'text-secondary' : ''}`}>
                          <input type="checkbox" checked={it.alreadyHave} onChange={(e) => toggle(it.id, e.target.checked)} className="check" />
                          <span className="flex-1">
                            <span className={`block ${it.alreadyHave ? 'line-through' : ''}`}>
                              {it.name}{!it.storeBrand && <span className="block text-footnote text-secondary">Name brand</span>}
                              {!it.alreadyHave && it.atHome && <span className="block text-footnote text-orange">You have {it.atHome} at home. Check it off if that is enough.</span>}
                              {!it.alreadyHave && (it.fromShortcut || it.forADrink) && <span className="block text-footnote text-secondary">{it.forADrink ? 'For a drink' : 'From a shortcut'}. It stays on your lists until you check it off.</span>}
                            </span>
                            {taps[it.id] === 'failed' && <span role="alert" className="block text-footnote text-red">Not saved. Please try again.</span>}
                          </span>
                          {it.amount && <span className="shrink-0 text-secondary">{it.amount}</span>}
                        </label>
                      </li>
                    ))}
                  </ul>
                </Group>
              ))}
            </section>
          ))}

          {orderable ? (
            <button type="button" onClick={startOrder} disabled={ordering || toBuy === 0} className="btn min-h-13 w-full bg-tint-fill text-white">
              {ordering && <Spinner />}{ordering ? 'Placing Order…' : `Start Ordering (${toBuy} Item${toBuy === 1 ? '' : 's'})`}
            </button>
          ) : (
            <div className="card flex gap-3 p-4 text-subhead">
              <Icon name="calendar" className="size-6 text-orange" />
              <p>This week starts in {daysOut} days. Ordering opens about a week before, because buying earlier risks food waste. You can review the grocery list now.</p>
            </div>
          )}
          <p role="status" className="text-center text-subhead text-secondary">{msg}</p>
        </>
      )}

      {/* Audit trail */}
      {run && (
        <Group title={`Order Audit Trail · ${run.status}`} footer={run.summary}>
          <ul className="divide-y divide-line">
            {run.decisions.map((d, i) => (
              <li key={i} className="px-4 py-2.5">
                <div className="flex justify-between gap-3">
                  <span className="font-medium">{d.itemName}</span>
                  <span className="shrink-0 text-footnote text-secondary">{d.store} · {d.choseStoreBrand ? 'Store brand' : 'Name brand'}</span>
                </div>
                <div className="text-footnote text-secondary">{d.reason}</div>
              </li>
            ))}
          </ul>
        </Group>
      )}
      <Link to="/spending" className="card flex min-h-12 items-center justify-between gap-3 px-4 py-2">
        <span>What You Spend
          {left !== null && <span className={`block text-footnote ${left < 0 ? 'text-orange' : 'text-secondary'}`}>{left < 0 ? `${dollars(-left)} over this month’s budget` : `${dollars(left)} left of this month’s budget`}</span>}
        </span>
        <Icon name="right" className="size-4 text-secondary" />
      </Link>
    </Page>
  )
}
