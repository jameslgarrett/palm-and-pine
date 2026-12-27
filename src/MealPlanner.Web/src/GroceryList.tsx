import { useEffect, useEffectEvent, useState, type FormEvent } from 'react'
import { Link } from 'react-router'
import { partsOf } from './aisles'
import { did } from './analytics'
import type { Shopper, ShoppingItem, ShoppingList } from './api'
import { useAuth } from './useAuth'
import { Icon } from './Icon'
import type { ListPlan } from './keptGroceries'
import { itemsIn, useGroceries } from './liveGroceries'
import { MoveItem } from './MoveItem'
import { SetAisles } from './SetAisles'
import { SuggestedItems } from './SuggestedItems'
import { Group, Note, Segmented, Sheet } from './ui'
import { zoneLabel } from './zones'

// A week's grocery list, to shop from with several people at once: say what you'll get, tick off what you got, and see what
// the others do while they do it. Rows stay where they are when somebody gets something, so nobody taps the wrong one.
export function GroceryList({ plan, first, byAisle, onByAisle, onGone }: {
  plan: ListPlan; first?: ShoppingList; byAisle: boolean; onByAisle: (byAisle: boolean) => void; onGone: () => void
}) {
  const { list, connected, seenAt, unsent, news, gone, groceries } = useGroceries(plan, first)
  const { loadFailed, refresh: loadAccount } = useAuth()
  const [item, setItem] = useState('')
  const [added, setAdded] = useState(0)
  const [others, setOthers] = useState<ShoppingItem>()   // what somebody else is getting, to take over
  const [editing, setEditing] = useState(false)          // each item has Move and Remove instead of who gets it
  const [moving, setMoving] = useState<{ item: ShoppingItem; category: string }>()
  const [aislesAt, setAislesAt] = useState<string>()     // the store that somebody says the aisles of

  useEffect(() => { if (gone) onGone() }, [gone, onGone])
  // The app was opened without a connection, and now there is one.
  const accountMissing = loadFailed && connected && !seenAt
  const getAccount = useEffectEvent(loadAccount)
  useEffect(() => { if (accountMissing) void getAccount() }, [accountMissing])

  async function refresh() {
    try { await groceries.load(true); groceries.say('List refreshed from the current plan') }
    catch { groceries.say('Could not refresh the list. Try again.') }
  }
  async function addItem(e: FormEvent) {
    e.preventDefault()
    if (!item.trim()) return
    try { await groceries.add(item.trim()) }
    catch { groceries.say('Could not add it. Try again.'); return }
    setItem(''); setAdded((n) => n + 1); groceries.say('Added to the list')
  }
  function remove(item: ShoppingItem) {
    groceries.remove(item, true)
    groceries.say(`Removed ${item.name}. You can put it back at the end of the list.`)
  }
  async function move(item: ShoppingItem, category: string | null, store: string | null) {
    try { await groceries.move(item, category, store) }
    catch { groceries.say(`Could not move ${item.name}. Try again.`, true); return }
    setMoving(undefined)
    const now = groceries.snapshot().list?.grouped.flatMap((s) => s.categories.map((c) => ({ store: s.store, ...c }))).find((c) => c.items.some((i) => i.id === item.id))
    if (now) groceries.say(`${item.name} is under ${zoneLabel(now.category)} at ${now.store} now`)
  }
  async function setAisles(aisles: { lineId: string; aisle: string }[]) {
    await groceries.setAisles(aisles)
    setAislesAt(undefined)
    groceries.say(aisles.length === 1 ? 'Aisle saved' : `${aisles.length} aisles saved`)
  }
  function got(item: ShoppingItem, checked: boolean) {
    groceries.got(item, checked)
    if (checked && toBuy.every((i) => i.id === item.id)) did('shopping done')   // it was the last one
  }
  async function copyList() {
    try { await navigator.clipboard.writeText(asText(plan, byAisle, list)); groceries.say('Copied to clipboard') }
    catch { groceries.say('Copy failed — select & copy manually') }
  }

  const items = itemsIn(list?.grouped)
  const removed = itemsIn(list?.removed)
  const toBuy = items.filter((i) => !i.alreadyHave)
  const inCart = items.filter((i) => i.gotBy).length
  const atHome = items.length - toBuy.length - inCart
  const setting = list?.grouped.find((s) => s.store === aislesAt)

  return (
    <>
      <div className="flex flex-wrap items-center gap-2 text-subhead print:hidden">
        <button type="button" onClick={copyList} aria-label="Copy grocery list" className="btn bg-fill px-4 text-tint"><Icon name="copy" className="size-4" />Copy</button>
        <button type="button" onClick={refresh} aria-label="Refresh grocery list" className="btn bg-fill px-4 text-tint"><Icon name="refresh" className="size-4" />Refresh</button>
        <Link to={`/order?week=${plan.weekStart}`} className="btn bg-fill px-4 text-tint"><Icon name="bag" className="size-4" />Order</Link>
      </div>

      {items.length > 0 && (
        <div className="flex items-start gap-3 px-1 text-subhead text-secondary">
          <div className="min-w-0 flex-1">
            <p>{toBuy.length} to buy · {inCart} in the cart · {atHome} already have</p>
            {list?.together && toBuy.length > 0 && <p className="print:hidden">{whoGetsWhat(toBuy)}</p>}
          </div>
          <button type="button" onClick={() => setEditing(!editing)} aria-label={editing ? 'Done editing the list' : 'Edit grocery list'}
            className="-my-3 min-h-11 shrink-0 px-2 font-semibold text-tint print:hidden">{editing ? 'Done' : 'Edit'}</button>
        </div>
      )}

      {items.length > 0 && (
        <Segmented label="Sort the list" value={byAisle ? 'aisle' : 'department'} onChange={(by) => onByAisle(by === 'aisle')} className="print:hidden"
          options={[{ value: 'department', label: 'By Department' }, { value: 'aisle', label: 'By Aisle' }]} />
      )}

      {!list || items.length === 0 ? <Note>No items yet.</Note> : list.grouped.map((store) => (
        <section key={store.store} className="space-y-4">
          <div className="px-1">
            <div className="flex items-baseline justify-between gap-3">
              <h2 className="min-w-0 text-title font-bold">{store.store}</h2>
              {byAisle && itemsIn([store]).some(hasAisle) && (
                <button type="button" onClick={() => setAislesAt(store.store)} aria-label={`Set aisles at ${store.store}`}
                  className="-my-3 min-h-11 shrink-0 px-2 text-subhead font-semibold text-tint print:hidden">Set Aisles</button>
              )}
            </div>
            {byAisle && <WithoutAisle items={itemsIn([store]).filter(hasAisle)} />}
          </div>
          {partsOf(store, byAisle).map((part) => (
            <Group key={part.key} title={part.title}
              action={list.together && !editing && <ZoneClaim zone={part.title} items={part.items} onClaim={(those, claimed) => groceries.claim(those, claimed)} />}>
              <ul className="divide-y divide-line">
                {[...part.items].sort((a, b) => Number(isAtHome(a)) - Number(isAtHome(b))).map((it) => (
                  <li key={it.id} className="flex items-center">
                    <label className={`flex min-h-13 min-w-0 flex-1 cursor-pointer items-center gap-3 py-2 pl-4 ${it.alreadyHave ? 'text-secondary' : ''}`}>
                      <input type="checkbox" checked={it.alreadyHave} onChange={(e) => got(it, e.target.checked)} className="check" />
                      <span className="min-w-0 flex-1">
                        <span className={it.alreadyHave ? 'line-through' : ''}>{it.name}</span>
                        <Details item={it} withAisle={!byAisle} />
                      </span>
                    </label>
                    <span className="flex shrink-0 justify-end pr-3 pl-2">
                      {editing ? (
                        <>
                          {it.name !== '(photo)' && <RowButton label={`Move ${it.name}`} onClick={() => setMoving({ item: it, category: it.category })} className="text-tint">Move</RowButton>}
                          <RowButton label={`Remove ${it.name}`} onClick={() => remove(it)} className="text-red">Remove</RowButton>
                        </>
                      )
                        : it.alreadyHave ? <span className="flex items-center gap-1 text-footnote text-green"><Icon name="check" className="size-4" />{it.gotBy ? `${nameOf(it.gotBy)} got it` : 'Have'}</span>
                        : (list.together || it.claimedBy) && <Claim item={it} onClaim={(claimed) => groceries.claim([it], claimed)} onOthers={() => setOthers(it)} />}
                    </span>
                  </li>
                ))}
              </ul>
            </Group>
          ))}
        </section>
      ))}

      {removed.length > 0 && (
        <div className="print:hidden">
          <Group title="Removed" footer="Nobody has to buy these this week.">
            <ul className="divide-y divide-line">
              {removed.map((it) => (
                <li key={it.id} className="flex min-h-13 items-center gap-3 py-1 pr-2 pl-4 text-secondary">
                  <span className="min-w-0 flex-1">
                    {it.name}
                    {list?.together && it.removedBy && <span className="block text-footnote">{nameOf(it.removedBy)} removed it</span>}
                  </span>
                  <RowButton label={`Put back ${it.name}`} onClick={() => groceries.remove(it, false)} className="text-tint">Put Back</RowButton>
                </li>
              ))}
            </ul>
          </Group>
        </div>
      )}

      <form onSubmit={addItem} className="card space-y-3 p-4 print:hidden">
        <h2 className="font-semibold">Add a Last-Minute Item</h2>
        <div className="flex gap-2">
          <input value={item} onChange={(e) => setItem(e.target.value)} placeholder="Paper towels" aria-label="Last-minute item" className="field min-w-0 flex-1 rounded-full" />
          <button type="submit" disabled={!item.trim()} className="btn bg-tint-fill text-white">Add</button>
        </div>
        <p className="text-footnote text-secondary">Do you buy it every week? Add it to your <Link to="/regular-items" className="text-tint">regular items</Link>.</p>
      </form>

      <SuggestedItems added={added} most={1} />

      {list && !list.together && (
        <p className="px-4 text-footnote text-secondary print:hidden">
          Shopping with someone? <Link to="/settings" className="text-tint">Invite them</Link> under Family Members. With their own
          sign-in you can each say what you’ll get, and see what the other one got.
        </p>
      )}

      <div className="pointer-events-none fixed inset-x-0 bottom-24 z-30 flex justify-center px-4 wide:bottom-6 short:bottom-3 print:hidden">
        <p role="status" className={connected && !news && !seenAt ? '' : 'glass rounded-3xl px-5 py-3 text-center text-subhead font-medium'}>
          {connected ? news || (seenAt && `This is the list from ${clock(seenAt)}. Looking for changes…`) : unsent > 0 ? `No connection. ${unsent} change${unsent === 1 ? '' : 's'} will be sent later.`
            : seenAt ? `No connection. This is the list from ${clock(seenAt)}.` : 'No connection. What others get doesn’t show up yet.'}
        </p>
      </div>

      {moving && list && (
        <MoveItem item={moving.item} category={moving.category} stores={list.stores} onClose={() => setMoving(undefined)}
          onMove={(category, store) => move(moving.item, category, store)} />
      )}

      {setting && (
        <SetAisles store={setting.store} items={partsOf(setting, false).flatMap((d) => d.items).filter(hasAisle)} onSave={setAisles} onClose={() => setAislesAt(undefined)} />
      )}

      {others && (
        <Sheet title={others.name} onClose={() => setOthers(undefined)}>
          <div className="space-y-4 px-5 pb-6">
            <p>{others.claimedBy?.name} is getting this.</p>
            <button type="button" onClick={() => { groceries.claim([others], true, true); setOthers(undefined) }} className="btn w-full bg-tint-fill text-white">I’ll Get It Instead</button>
          </div>
        </Sheet>
      )}
    </>
  )
}

/** "2:32 PM", or "Tuesday 2:32 PM" when that was another day. */
function clock(time: number) {
  const then = new Date(time)
  const day = then.toDateString() === new Date().toDateString() ? {} : { weekday: 'long' } as const
  return then.toLocaleString(undefined, { ...day, hour: 'numeric', minute: '2-digit' })
}

const nameOf = (shopper: Shopper) => (shopper.you ? 'You' : shopper.name)
const isAtHome = (item: ShoppingItem) => item.alreadyHave && !item.gotBy
/** Something to walk to. Every photo has the same name, so the app couldn't remember which of them is where. */
const hasAisle = (item: ShoppingItem) => !isAtHome(item) && item.name !== '(photo)'

function WithoutAisle({ items }: { items: ShoppingItem[] }) {
  const missing = items.filter((i) => !i.aisle).length
  if (missing === 0) return null
  return (
    <p className="text-subhead text-secondary print:hidden">
      {missing === items.length ? 'No aisles yet. Set them once, and every later list has them.' : `${missing} without an aisle, at the end`}
    </p>
  )
}

function Details({ item, withAisle }: { item: ShoppingItem; withAisle: boolean }) {
  const details = [item.amount, withAisle && item.aisle?.label, !item.storeBrand && 'Name brand', item.fromShortcut && 'From a shortcut', item.forADrink && 'For a drink'].filter(Boolean)
  return (
    <>
      {details.length > 0 && <span className="block text-footnote text-secondary">{details.join(' · ')}</span>}
      {!item.alreadyHave && item.atHome && <span className="block text-footnote text-orange">You have {item.atHome} at home</span>}
    </>
  )
}

function RowButton({ label, onClick, className, children }: { label: string; onClick: () => void; className: string; children: string }) {
  return <button type="button" onClick={onClick} aria-label={label} className={`min-h-11 shrink-0 px-2 text-subhead print:hidden ${className}`}>{children}</button>
}

/** Who is getting an item. Tapping it says that you will, that you won't after all, or asks to take it over. */
function Claim({ item, onClaim, onOthers }: { item: ShoppingItem; onClaim: (claimed: boolean) => void; onOthers: () => void }) {
  const by = item.claimedBy
  const look = !by ? 'bg-fill text-tint' : by.you ? 'bg-tint-fill text-white' : 'bg-fill text-orange'
  return (
    <button type="button" onClick={() => (!by ? onClaim(true) : by.you ? onClaim(false) : onOthers())}
      aria-label={!by ? `I’ll get it: ${item.name}` : by.you ? `You are getting ${item.name}` : `${by.name} is getting ${item.name}`}
      className={`inline-flex min-h-11 max-w-32 items-center gap-1 rounded-full px-3.5 text-footnote font-semibold print:hidden ${look}`}>
      {by && <Icon name="cart" className="size-4 shrink-0" />}<span className="truncate">{by ? nameOf(by) : 'I’ll get it'}</span>
    </button>
  )
}

/** Takes everything in a part of the store that nobody is getting yet, or lets go of it again. */
function ZoneClaim({ zone, items, onClaim }: { zone: string; items: ShoppingItem[]; onClaim: (items: ShoppingItem[], claimed: boolean) => void }) {
  const free = items.filter((i) => !i.alreadyHave && !i.claimedBy)
  const mine = items.filter((i) => !i.alreadyHave && i.claimedBy?.you)
  if (free.length + mine.length < 2) return null   // the item's own button does it
  const label = free.length > 0 ? 'I’ll Get These' : 'Let Go'
  return (
    <button type="button" onClick={() => (free.length > 0 ? onClaim(free, true) : onClaim(mine, false))} aria-label={`${label}: ${zone}`}
      className="-my-3 min-h-11 text-subhead font-semibold text-tint print:hidden">{label}</button>
  )
}

function whoGetsWhat(toBuy: ShoppingItem[]) {
  const counts = new Map<string, number>()
  for (const { claimedBy } of toBuy) {
    if (!claimedBy) continue
    const who = claimedBy.you ? 'You’re' : `${claimedBy.name} is`
    counts.set(who, (counts.get(who) ?? 0) + 1)
  }
  if (counts.size === 0) return 'Shopping together? Say what you’ll get, so nobody gets it twice.'
  const free = toBuy.filter((i) => !i.claimedBy).length
  return [...[...counts].map(([who, n]) => `${who} getting ${n}`), `${free} unclaimed`].join(' · ')
}

/** Plain-text export — paste into Walmart search, Notes, or a text to whoever's shopping. */
function asText(plan: ListPlan, byAisle: boolean, list?: ShoppingList) {
  if (!list) return ''
  const lines: string[] = [`Grocery list — week of ${plan.weekStart}`, '']
  const have: string[] = []
  for (const store of list.grouped) {
    lines.push(store.store.toUpperCase())
    for (const part of partsOf(store, byAisle)) {
      const toBuy = part.items.filter((i) => !i.alreadyHave)
      part.items.filter((i) => i.alreadyHave).forEach((i) => have.push(i.name))
      if (toBuy.length === 0) continue
      lines.push(`  ${part.title}`)
      for (const it of toBuy) lines.push(`    - ${it.name}${it.amount ? ` · ${it.amount}` : ''}${it.atHome ? ` (${it.atHome} at home)` : ''}`)
    }
    lines.push('')
  }
  if (have.length) lines.push(`Already have (skipped): ${have.join(', ')}`)
  return lines.join('\n').trim()
}
