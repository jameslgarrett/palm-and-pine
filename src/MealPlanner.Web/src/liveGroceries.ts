import { useState, useSyncExternalStore } from 'react'
import { api, HttpError, type Shopper, type ShoppingItem, type ShoppingList, type ShoppingStore } from './api'
import { dropChange, dropList, keepChange, keepList, keptList, plansWithUnsent, unsentChanges, type Change, type ListPlan } from './keptGroceries'
import { signInEvents } from './signIn'

// A week's grocery list while people shop for it. What this person does shows at once and is sent in the background. What
// others do arrives by itself. Stores have bad reception, so what could not be sent waits here and is sent later, also when the
// app was closed in the meantime.

type State = {
  list?: ShoppingList      // the latest from the server
  unsent: Change[]
  connected: boolean
  seenAt?: number          // while all we have is what this phone kept: when it was last up to date
  news: string             // a short message, for a few seconds
  gone: boolean            // the plan was deleted, or this person left the household
}

const FIRST_ANSWER_MS = 10_000
const SILENCE_MS = 35_000    // the server sends something every 15 seconds, so by then the connection is lost
const RETRY_MS = 3_000
const NEWS_MS = 5_000
const WARNING_MS = 10_000

const YOU: Shopper = { name: '', you: true }
export const itemsIn = (stores?: ShoppingStore[]) => stores?.flatMap((s) => s.categories.flatMap((c) => c.items)) ?? []

type WithoutId<T> = T extends unknown ? Omit<T, 'id'> : never

class Groceries {
  readonly planId: string
  state: State
  private listeners = new Set<() => void>()
  private connection?: AbortController
  private watching = false
  private sending = false
  private resting = new Set<() => void>()
  private newsTimer?: number
  private warning = false      // the news is about something to put right, so smaller news must not take its place

  constructor(planId: string) {
    this.planId = planId
    const kept = keptList(planId)
    this.state = { list: kept?.list, seenAt: kept?.seenAt, unsent: unsentChanges(planId), connected: true, news: '', gone: false }
  }

  snapshot = () => this.state

  subscribe = (listener: () => void) => {
    this.listeners.add(listener)
    if (this.listeners.size === 1) {
      document.addEventListener('visibilitychange', this.onVisibility)
      window.addEventListener('online', this.reconnect)
      window.addEventListener('offline', this.onOffline)
      if (this.state.news) this.showNews()
    }
    void this.watch()
    void this.send()
    return () => {
      this.listeners.delete(listener)
      if (this.listeners.size) return
      document.removeEventListener('visibilitychange', this.onVisibility)
      window.removeEventListener('online', this.reconnect)
      window.removeEventListener('offline', this.onOffline)
      this.connection?.abort()
    }
  }

  // ---- What this person does ----

  got(item: ShoppingItem, got: boolean) { this.change({ lineIds: [item.id], got }) }
  remove(item: ShoppingItem, removed: boolean) { this.change({ lineIds: [item.id], removed }) }
  claim(items: ShoppingItem[], claimed: boolean, takeOver = false) { this.change({ lineIds: items.map((i) => i.id), claimed, takeOver }) }

  /** Gets the list again, or has the server make it again from the plan. Throws when that fails. */
  async load(rebuild = false) { this.accept(await api.shoppingList(this.planId, rebuild)) }

  /** Puts a last-minute item on the list. Throws when that fails. */
  async add(text: string) {
    await api.addSuggestion(this.planId, { type: 'AddItem', text })
    await this.load().catch(() => {})   // it is on the list by now, and the next update brings it too
  }

  /** Moves an item for good, see api.moveItem. Throws when that fails. */
  async move(item: ShoppingItem, category: string | null, store: string | null) { this.accept(await api.moveItem(this.planId, item.id, category, store)) }

  /** Says in which aisles items are, for good. Throws when that fails. */
  async setAisles(aisles: { lineId: string; aisle: string }[]) { this.accept(await api.setAisles(this.planId, aisles)) }

  say(news: string, warning = false) {
    if (this.warning && !warning) return
    this.warning = warning
    this.set({ news })
    this.showNews()
  }

  /** Takes the news away after a while, but not before somebody could see it. */
  private showNews() {
    clearTimeout(this.newsTimer)
    if (!this.listeners.size) return
    this.newsTimer = window.setTimeout(() => { this.warning = false; this.set({ news: '' }) }, this.warning ? WARNING_MS : NEWS_MS)
  }

  private change(done: WithoutId<Change>) {
    const change: Change = { ...done, id: `${Date.now()}-${Math.random()}` }
    keepChange(this.planId, change)
    this.set({ unsent: [...this.state.unsent, change] })
    void this.send()
  }

  /** One after another and in order, so the last thing somebody did is also the last thing the server hears. */
  async send() {
    if (this.sending) return
    this.sending = true
    while (this.state.unsent.length) {
      const change = this.state.unsent[0]
      try {
        const list = 'got' in change
          ? await api.setGot(this.planId, change.lineIds[0], change.got)
          : 'removed' in change ? await api.setRemoved(this.planId, change.lineIds[0], change.removed)
          : await api.setClaims(this.planId, change.lineIds, change.claimed, change.takeOver)
        this.sent(change)
        this.set({ connected: true })
        this.accept(list)
        this.reportConflict(change)
      } catch (e) {
        if (e instanceof HttpError && e.status < 500) {
          const { grouped = [], removed = [] } = this.state.list ?? {}
          const name = itemsIn([...grouped, ...removed]).find((i) => i.id === change.lineIds[0])?.name ?? 'That item'
          this.sent(change)
          this.say(`${name} is no longer on the list.`, true)
          await this.load().catch(() => {})
        } else {
          this.set({ connected: false })
          await this.rest()
        }
      }
    }
    this.sending = false
  }

  private sent(change: Change) {
    dropChange(change.id)
    this.set({ unsent: this.state.unsent.filter((c) => c !== change) })
  }

  forget() { this.set({ unsent: [] }) }

  /** Two people can do the same thing at the same moment. The first one counts, and the other one has to know. */
  private reportConflict(change: Change) {
    const item = itemsIn(this.state.list?.grouped).find((i) => i.id === change.lineIds[0])
    if (!item || change.lineIds.length > 1) return
    if ('got' in change) {
      if (change.got && item.gotBy && !item.gotBy.you) this.say(`${item.gotBy.name} got ${item.name} too, so you may have it twice.`, true)
    } else if ('claimed' in change && change.claimed && item.claimedBy && !item.claimedBy.you) this.say(`${item.claimedBy.name} is already getting ${item.name}.`, true)
  }

  // ---- What others do ----

  /** Keeps the list if it is later than the one we have, and tells what somebody else got or removed in the meantime. */
  accept(list: ShoppingList) {
    const before = this.state.list
    if (before && list.readAt < before.readAt) return
    this.set({ list, seenAt: undefined })
    this.keep()
    if (!before) return
    const had = new Set(itemsIn(before.grouped).filter((i) => i.alreadyHave).map((i) => i.id))
    const mine = new Set(this.state.unsent.flatMap((c) => c.lineIds))
    const fresh = itemsIn(list.grouped).filter((i) => i.gotBy && !i.gotBy.you && !had.has(i.id) && !mine.has(i.id))
    const names = [...new Set(fresh.map((i) => i.gotBy!.name))]
    if (fresh.length) this.say(`${names.join(' and ')} got ${fresh.length === 1 ? fresh[0].name : `${fresh.length} items`}`)

    const wasRemoved = new Set(itemsIn(before.removed).map((i) => i.id))
    const gone = itemsIn(list.removed).filter((i) => i.removedBy && !i.removedBy.you && !wasRemoved.has(i.id))
    // Somebody who said that they would get it may be looking for it right now.
    if (gone.length) this.say(`${gone[0].removedBy!.name} removed ${gone.length === 1 ? gone[0].name : `${gone.length} items`}`, gone.some((i) => i.claimedBy?.you))
  }

  /** For the plan's week, which only the page knows. */
  weekStart?: string
  private keep() { if (this.weekStart && this.state.list) keepList({ id: this.planId, weekStart: this.weekStart }, this.state.list) }

  private get onScreen() { return this.listeners.size > 0 && document.visibilityState === 'visible' && !this.state.gone }

  /** Listens for as long as somebody can see the list, and connects again whenever that ends. */
  private async watch() {
    if (this.watching) return
    this.watching = true
    while (this.onScreen) {
      const connection = this.connection = new AbortController()
      let silence = window.setTimeout(() => connection.abort('silent'), FIRST_ANSWER_MS)
      try {
        for await (const event of api.watchShoppingList(this.planId, connection.signal)) {
          clearTimeout(silence)
          silence = window.setTimeout(() => connection.abort('silent'), SILENCE_MS)
          if (!this.state.connected) { this.set({ connected: true }); this.wake() }
          if (event.type === 'list') this.accept(JSON.parse(event.data))
          else this.keep()   // still up to date
        }
      } catch (e) {
        if (e instanceof HttpError && (e.status === 403 || e.status === 404)) this.leave()
        else if (connection.signal.reason === undefined || connection.signal.reason === 'silent') this.set({ connected: false })
      } finally { clearTimeout(silence) }
      if (this.onScreen && !connection.signal.aborted) await this.rest()
    }
    this.watching = false
  }

  private leave() {
    all.delete(this.planId)
    dropList(this.planId)
    for (const change of this.state.unsent) dropChange(change.id)
    this.set({ gone: true, unsent: [] })
  }

  // ---- The connection ----

  /** A locked phone or a hidden tab doesn't listen. It gets everything it missed when it is back. */
  private onVisibility = () => {
    if (document.visibilityState === 'hidden') { this.connection?.abort(); return }
    this.wake()
    void this.watch()
  }
  private onOffline = () => { this.set({ connected: false }); this.reconnect() }
  private reconnect = () => { this.connection?.abort('again'); this.wake() }

  /** Waits before the next try, or until there is a reason to think that it will work. */
  private rest() {
    return new Promise<void>((resolve) => {
      const done = () => { clearTimeout(timer); this.resting.delete(done); resolve() }
      const timer = setTimeout(done, RETRY_MS)
      this.resting.add(done)
    })
  }
  private wake() { for (const done of [...this.resting]) done() }

  private set(change: Partial<State>) {
    this.state = { ...this.state, ...change }
    for (const listener of this.listeners) listener()
  }
}

// Kept while the app is open, so that what waits to be sent is not lost by opening another page or week.
const all = new Map<string, Groceries>()
// The next person to sign in on this phone may be somebody else.
signInEvents.addEventListener('ended', () => { for (const groceries of all.values()) groceries.forget(); all.clear() })

function groceriesOf(planId: string, weekStart?: string) {
  const groceries = all.get(planId) ?? new Groceries(planId)
  groceries.weekStart ??= weekStart
  all.set(planId, groceries)
  return groceries
}

/** Gets ready for the store while there is a connection: sends what waited, and keeps the latest list on this phone. */
export async function prepareForStore() {
  for (const planId of plansWithUnsent()) void groceriesOf(planId).send()
  const plan = await api.currentPlan()
  if (plan) groceriesOf(plan.id, plan.weekStart).accept(await api.shoppingList(plan.id))
}

/** The list of this plan with everything this person did, whether it was sent or not. `first` is the list to start with. */
export function useGroceries(plan: ListPlan, first?: ShoppingList) {
  const [groceries] = useState(() => {
    const known = groceriesOf(plan.id, plan.weekStart)
    if (first) known.accept(first)
    return known
  })
  const { list, unsent, ...state } = useSyncExternalStore(groceries.subscribe, groceries.snapshot)
  return { ...state, groceries, list: list && unsent.reduce(withChange, list), unsent: unsent.length }
}

function withChange(list: ShoppingList, change: Change): ShoppingList {
  if ('removed' in change) {
    const [id] = change.lineIds
    const [from, to] = change.removed ? [list.grouped, list.removed] : [list.removed, list.grouped]
    const [left, moved] = move(id, from, to)
    return change.removed ? { ...list, grouped: left, removed: moved } : { ...list, removed: left, grouped: moved }
  }
  const changed = (item: ShoppingItem): ShoppingItem => {
    if (!change.lineIds.includes(item.id)) return item
    if ('got' in change) return { ...item, alreadyHave: change.got, gotBy: change.got ? item.gotBy ?? YOU : null }
    return { ...item, claimedBy: change.claimed ? YOU : null }
  }
  return { ...list, grouped: eachZone(list.grouped, (items) => items.map(changed)) }
}

const eachZone = (stores: ShoppingStore[], change: (items: ShoppingItem[], store: string, category: string) => ShoppingItem[]) =>
  stores.map((s) => ({ ...s, categories: s.categories.map((c) => ({ ...c, items: change(c.items, s.store, c.category) })) }))

/** Takes an item out of its store and department here, and puts it into the same ones there. */
function move(id: string, from: ShoppingStore[], to: ShoppingStore[]): [ShoppingStore[], ShoppingStore[]] {
  for (const { store, categories } of from) {
    for (const { category, items } of categories) {
      const item = items.find((i) => i.id === id)
      if (!item) continue
      const left = eachZone(from, (those) => those.filter((i) => i.id !== id))
        .map((s) => ({ ...s, categories: s.categories.filter((c) => c.items.length) })).filter((s) => s.categories.length)
      const stores = to.some((s) => s.store === store) ? to : [...to, { store, categories: [] }]
      const zones = stores.map((s) => (s.store !== store || s.categories.some((c) => c.category === category) ? s
        : { ...s, categories: [...s.categories, { category, items: [] }] }))
      return [left, eachZone(zones, (those, s, c) => (s !== store || c !== category ? those
        : [...those, item].sort((a, b) => a.name.localeCompare(b.name))))]
    }
  }
  return [from, to]   // somebody else did it already
}
