import { useCallback, useEffect, useState } from 'react'
import { Link } from 'react-router'
import { api, HttpError, type Purchase, type PurchasedItem, type Spending as Spent, type SpendingMonth } from '../api'
import { dayLabel, parseIso, today } from '../dates'
import { Icon } from '../Icon'
import { dollars, readAmount } from '../money'
import { SpendingChart } from '../SpendingChart'
import { storeColor } from '../storeColors'
import { Group, Note, Page, PopUp, Problem, Segmented } from '../ui'
import { useAnswer } from '../useAnswer'

const firstOf = (date: string) => `${date.slice(0, 7)}-01`
const monthName = (month: string) => parseIso(month).toLocaleDateString(undefined, { month: 'long', ...(month.slice(0, 4) !== today().slice(0, 4) && { year: 'numeric' }) })

/** What the household spent on groceries. Claude Desktop records what it ordered, and people add what they paid in a store. */
export default function Spending() {
  const [spent, show] = useAnswer<Spent | null>(null)
  const [ownStores, setOwnStores] = useState<string[]>([])
  const [shown, setShown] = useState(6)
  const [chosen, setChosen] = useState<string>()   // a month, or the latest one
  const [busy, setBusy] = useState(false)
  const [msg, setMsg] = useState('')
  const [error, setError] = useState('')

  const load = useCallback(() => show(api.spending()), [show])
  useEffect(() => {
    load().catch(() => setError('Could not load what you spent. Reload this page to try again.'))
    api.stores().then((all) => setOwnStores(all.map((s) => s.name))).catch(() => {})   // a store can be typed too
  }, [load])

  async function run(action: () => Promise<string>) {
    setBusy(true); setMsg(''); setError('')
    try { setMsg(await action()); await load(); return true }
    catch (e) { setError(e instanceof HttpError && e.status < 500 ? e.message : 'That didn’t work. Please try again.'); return false }
    finally { setBusy(false) }
  }
  const add = (store: string, total: number, date: string) => run(async () => {
    await api.addPurchase({ store, total, date })
    setChosen(firstOf(date))
    if (!months.some((m) => m.month === firstOf(date))) setShown(12)
    return `Added ${dollars(total)} at ${store}.`
  })
  function remove({ id, store, total, date }: Purchase) {
    if (!confirm(`Remove ${total === null ? 'this order' : dollars(total)} at ${store} on ${dayLabel(date)}? This can’t be undone.`)) return
    void run(async () => { await api.removePurchase(id); return 'Removed.' })
  }

  const budgetFor = (budget: number | null) => run(async () => {
    await api.saveBudget(budget)
    return budget === null ? 'You have no budget now.' : `Your budget is ${dollars(budget)} a month.`
  })

  const months = spent?.months.slice(-shown) ?? []
  const at = Math.max(0, months.findIndex((m) => m.month === (chosen ?? months[months.length - 1]?.month)))
  const month = months[at]
  const before = spent?.months[(spent.months.length - months.length) + at - 1]
  const isEmpty = spent?.months.every((m) => m.purchases.length === 0)

  return (
    <Page title="What You Spend" subtitle="Groceries, by month and store">
      <Link to="/settings" className="tap inline-flex items-center gap-1 text-tint"><Icon name="left" className="size-4" />Household</Link>
      {isEmpty && <Note>Nothing here yet. Add what you paid in a store below, or show Claude Desktop the receipt. When it helps you order, it adds that itself.</Note>}
      {spent && month && !isEmpty && (
        <>
          <section aria-label={monthName(month.month)} className="card space-y-4 p-4">
            <div className="flex flex-wrap items-end justify-between gap-3">
              <div>
                <h2 className="text-subhead text-secondary">{monthName(month.month)}{month.month === firstOf(today()) && ' so far'}</h2>
                <p className="text-large-title font-bold tracking-tight">{dollars(month.total)}</p>
                {before && <p className="text-footnote text-secondary">{monthName(before.month)}: {dollars(before.total)}</p>}
              </div>
              <Segmented label="Months to show" value={shown} onChange={setShown} options={[{ value: 6, label: '6 Months' }, { value: 12, label: '12 Months' }]} />
            </div>
            {spent.budget !== null && <AgainstBudget month={month} budget={spent.budget} />}
            <SpendingChart months={months} stores={spent.stores} budget={spent.budget} chosen={month.month} onChoose={setChosen} />
          </section>
          <Group title={`${monthName(month.month)} by Store`}>
            {month.byStore.length === 0 ? <p className="px-4 py-3 text-secondary">Nothing spent</p> : (
              <ul className="divide-y divide-line">
                {[...month.byStore].sort((a, b) => b.total - a.total).map((s) => (
                  <li key={s.store} className="flex min-h-11 items-center gap-3 px-4 py-2">
                    <span aria-hidden className={`size-3 shrink-0 rounded-sm ${storeColor(spent.stores, s.store)}`} />
                    <span className="min-w-0 flex-1 break-words">{s.store}</span>
                    <span className="tabular-nums">{dollars(s.total)}</span>
                  </li>
                ))}
              </ul>
            )}
          </Group>
        </>
      )}

      {spent && <AddPurchase stores={[...new Set([...ownStores, ...spent.stores])]} earliest={spent.months[0].month} busy={busy} onAdd={add} />}
      {spent && <Budget key={spent.budget} saved={spent.budget} busy={busy} onSave={budgetFor} />}
      <div role="status" className="px-1 text-subhead text-green empty:hidden">{msg}</div>
      <Problem className="px-1">{error}</Problem>

      {month && month.purchases.length > 0 && (
        <Group title={`Purchases in ${monthName(month.month)}`} footer={month.purchases.some((p) => p.total === null) && 'An order without a total isn’t counted. If you know what it cost, remove it and add the amount above.'}>
          <ul className="divide-y divide-line">
            {month.purchases.map((p) => (
              <Bought key={p.id} purchase={p} busy={busy} onRemove={() => remove(p)} />
            ))}
          </ul>
        </Group>
      )}
    </Page>
  )
}

/** How a month did, or how much of this one is left. */
function AgainstBudget({ month, budget }: { month: SpendingMonth; budget: number }) {
  const isNow = month.month === firstOf(today())
  const left = budget - month.total
  const days = isNow ? daysLeft() : 0
  return (
    <div className="space-y-1.5">
      <div aria-hidden className="h-2 overflow-hidden rounded-full bg-fill">
        <div className={`h-full rounded-full ${left < 0 ? 'bg-orange' : 'bg-tint-fill'}`} style={{ width: `${Math.min(100, (month.total / budget) * 100)}%` }} />
      </div>
      <p className={`text-subhead ${left < 0 ? 'text-orange' : ''}`}>
        {left < 0 ? <><Icon name="alert" className="mr-1 inline size-4 align-[-0.2em]" />{dollars(-left)} over</> : `${dollars(left)} ${isNow ? 'left of' : 'under'}`} your budget of {dollars(budget)}
        {days > 0 && <span className="block text-footnote text-secondary">{days} {days === 1 ? 'day' : 'days'} to go</span>}
      </p>
    </div>
  )
}

function daysLeft() {
  const now = parseIso(today())
  return new Date(now.getFullYear(), now.getMonth() + 1, 0).getDate() - now.getDate()
}

/** One purchase. When it is known what was in it, a tap shows that. */
function Bought({ purchase: p, busy, onRemove }: { purchase: Purchase; busy: boolean; onRemove: () => void }) {
  const [open, setOpen] = useState(false)
  const [items, setItems] = useState<PurchasedItem[]>()
  const [error, setError] = useState('')
  function toggle() {
    setOpen(!open); setError('')
    if (!open && !items) api.purchasedItems(p.id).then(setItems, () => setError('Could not load what you bought. Close this and tap it again.'))
  }
  const what = (
    <>
      <span className="min-w-0 flex-1 break-words">{p.store}
        <span className="block text-footnote text-secondary">{dayLabel(p.date)}{p.items > 0 && ` · ${p.items} item${p.items === 1 ? '' : 's'}`}</span>
      </span>
      <span className={p.total === null ? 'text-secondary' : 'tabular-nums'}>{p.total === null ? 'No total' : dollars(p.total)}</span>
    </>
  )
  return (
    <li>
      <div className="flex min-h-13 items-center py-1 pr-1 pl-4">
        {p.items === 0 ? <div className="flex min-w-0 flex-1 items-center gap-3">{what}</div> : (
          <button type="button" aria-expanded={open} onClick={toggle} className="flex min-h-11 min-w-0 flex-1 items-center gap-3 text-left">
            {what}<Icon name="right" className={`size-4 shrink-0 text-secondary ${open ? 'rotate-90' : ''}`} />
          </button>
        )}
        <button type="button" onClick={onRemove} disabled={busy} aria-label={`Remove ${p.total === null ? 'the order' : dollars(p.total)} at ${p.store}, ${dayLabel(p.date)}`} className="icon-btn text-secondary">
          <Icon name="x" className="size-4" />
        </button>
      </div>
      {open && (
        <div className="px-4 pb-3">
          <Problem>{error}</Problem>
          <ul aria-label={`Bought at ${p.store}, ${dayLabel(p.date)}`} className="space-y-1 text-subhead">
            {items?.map((i) => (
              <li key={i.id} className="flex justify-between gap-3">
                <span className="min-w-0 break-words">{i.name}{i.amount && <span className="text-secondary"> · {i.amount}</span>}</span>
                {i.price !== null && <span className="text-secondary tabular-nums">{dollars(i.price)}</span>}
              </li>
            ))}
          </ul>
        </div>
      )}
    </li>
  )
}

const ANOTHER = '\n'   // no store is called that

function Budget({ saved, busy, onSave }: { saved: number | null; busy: boolean; onSave: (budget: number | null) => void }) {
  const [typed, setTyped] = useState(saved === null ? '' : dollars(saved).replace(/\.00$/, ''))
  const budget = typed.trim() ? readAmount(typed) : null
  return (
    <form aria-label="Monthly budget" className="card space-y-3 p-4" onSubmit={(e) => { e.preventDefault(); if (budget !== undefined) onSave(budget) }}>
      <h2 className="font-semibold">Monthly Budget</h2>
      <div className="flex items-center gap-2">
        <input value={typed} onChange={(e) => setTyped(e.target.value)} inputMode="decimal" placeholder="None" aria-label="Budget for a month" maxLength={12} className="field w-28" />
        <button type="submit" disabled={busy || budget === undefined || budget === saved} className="btn bg-fill px-5 text-tint disabled:opacity-40">Save</button>
      </div>
      <p className="text-footnote text-secondary">What you want to spend on groceries in a month at most. The dashed line in the chart shows it. Leave it empty for no budget.</p>
    </form>
  )
}

function AddPurchase({ stores, earliest, busy, onAdd }: { stores: string[]; earliest: string; busy: boolean; onAdd: (store: string, total: number, date: string) => Promise<boolean> }) {
  const [amount, setAmount] = useState('')
  const [picked, setPicked] = useState<string>()
  const [other, setOther] = useState('')
  const [date, setDate] = useState(today())
  const choice = picked ?? stores[0] ?? ANOTHER
  const store = choice === ANOTHER ? other.trim() : choice
  const total = readAmount(amount)

  return (
    <form aria-label="Add what you paid" className="card space-y-3 p-4"
      onSubmit={async (e) => { e.preventDefault(); if (total && store && await onAdd(store, total, date)) { setAmount(''); setOther(''); setPicked(undefined); setDate(today()) } }}>
      <h2 className="font-semibold">Add What You Paid</h2>
      <div className="flex flex-wrap items-center gap-2">
        <input value={amount} onChange={(e) => setAmount(e.target.value)} inputMode="decimal" placeholder="$0.00" aria-label="What you paid" maxLength={12} className="field w-28" />
        <PopUp label="Store" value={choice} onChange={setPicked}>
          {stores.map((s) => <option key={s} value={s}>{s}</option>)}
          <option value={ANOTHER}>Another store</option>
        </PopUp>
        <input type="date" value={date} min={earliest} max={today()} onChange={(e) => setDate(e.target.value)} required aria-label="Day" className="field w-auto" />
      </div>
      {choice === ANOTHER && <input value={other} onChange={(e) => setOther(e.target.value)} placeholder="Name of the store" aria-label="Name of the store" maxLength={60} className="field" />}
      {amount.trim() && !total && <p className="text-footnote text-orange">Type an amount, such as 84.20.</p>}
      <button type="submit" disabled={busy || !total || !store} className="btn w-full bg-tint-fill text-white">Add</button>
    </form>
  )
}
