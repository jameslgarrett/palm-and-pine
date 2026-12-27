import { useState } from 'react'
import type { ShoppingItem, ShoppingStore } from './api'
import { zoneLabel } from './zones'

// For whoever goes to the store: the grocery list in the order of the aisles.

const KEY = 'groceriesByAisle'

/** Whether this phone shows the list by aisle. It stays that way until somebody changes it. */
export function useByAisle(): [boolean, (byAisle: boolean) => void] {
  const [byAisle, setByAisle] = useState(() => localStorage.getItem(KEY) === 'yes')
  return [byAisle, (on) => {
    setByAisle(on)
    try { localStorage.setItem(KEY, on ? 'yes' : 'no') } catch { /* then only while the page is open */ }
  }]
}

export type PlacedItem = ShoppingItem & { category: string }
/** An aisle, or a department. */
export type StorePart = { key: string; title: string; items: PlacedItem[] }

/** A store's items by department, or by aisle with the ones that have no aisle yet at the end. */
export function partsOf({ categories }: ShoppingStore, byAisle: boolean): StorePart[] {
  const departments = categories.map(({ category, items }): StorePart => ({ key: category, title: zoneLabel(category), items: items.map((i) => ({ ...i, category })) }))
  if (!byAisle) return departments
  const aisles = new Map<string, StorePart & { order: number }>()
  for (const item of departments.flatMap((d) => d.items)) {
    if (!item.aisle) continue
    const { label, order } = item.aisle
    if (!aisles.has(label)) aisles.set(label, { key: `aisle ${label}`, title: label, order, items: [] })
    aisles.get(label)!.items.push(item)
  }
  for (const { items } of aisles.values()) items.sort((a, b) => a.name.localeCompare(b.name))
  return [
    ...[...aisles.values()].sort((a, b) => a.order - b.order),
    ...departments.map((d) => ({ ...d, items: d.items.filter((i) => !i.aisle) })).filter((d) => d.items.length > 0),
  ]
}

// Stores whose own website says in which aisle an item is, once somebody has chosen their store there. The person looks it up:
// Walmart, for one, doesn't let programs collect it.
const SITES = [
  { name: /wal-?mart/i, search: 'https://www.walmart.com/search?q=' },
  { name: /sam['’]?s club/i, search: 'https://www.samsclub.com/search?q=' },
  { name: /kroger/i, search: 'https://www.kroger.com/search?query=' },
]

/** Finds an item on the store's own website. Nothing for a store that the app doesn't know. */
export function lookUpAt(store: string): ((item: string) => string) | undefined {
  const site = SITES.find((s) => s.name.test(store))
  return site && ((item) => site.search + encodeURIComponent(item.replace(/\(.*?\)/g, '').split(',')[0].trim()))
}
