import { getActiveTenant, type Plan, type ShoppingList } from './api'
import { personal } from './signedInAs'

// What this phone keeps of the grocery lists for a store without reception: each list as it was last seen, and what this
// person did that wasn't sent yet. It is still there after the app was closed. Signing out deletes it (see signIn.ts).

export type ListPlan = Pick<Plan, 'id' | 'weekStart'>
export type KeptList = { household: string; plan: ListPlan; list: ShoppingList; seenAt: number }

/** Something this person did that the server may not know yet. */
export type Change = { id: string; lineIds: string[] } & ({ got: boolean } | { claimed: boolean; takeOver: boolean } | { removed: boolean })
type Unsent = { household: string; planId: string; change: Change }

const LISTS = 'groceryLists'
const UNSENT = 'unsentGroceries'
const MOST_LISTS = 4

function read<T extends { household: string }>(key: string): T[] {
  try { return JSON.parse(personal.getItem(key) ?? '[]') } catch { return [] }
}
/** Without room for it, everything still works for as long as the page is open. */
function write(key: string, all: unknown[]) {
  try { personal.setItem(key, JSON.stringify(all)) } catch { /* see above */ }
}
const ours = (kept: { household: string }) => kept.household === getActiveTenant()

/** The lists of the household that is open, the latest week first. */
export const keptLists = () => read<KeptList>(LISTS).filter(ours).sort((a, b) => b.plan.weekStart.localeCompare(a.plan.weekStart))
export const keptList = (planId: string) => keptLists().find((k) => k.plan.id === planId)

export function keepList(plan: ListPlan, list: ShoppingList) {
  const others = read<KeptList>(LISTS).filter((k) => k.plan.id !== plan.id)
  write(LISTS, [{ household: getActiveTenant(), plan, list, seenAt: Date.now() }, ...others].slice(0, MOST_LISTS))
}
export const dropList = (planId: string) => write(LISTS, read<KeptList>(LISTS).filter((k) => k.plan.id !== planId))

// Changes are added and taken away one by one, because the app can be open twice in the same browser.
export const unsentChanges = (planId: string) => read<Unsent>(UNSENT).filter((u) => ours(u) && u.planId === planId).map((u) => u.change)
export const plansWithUnsent = () => [...new Set(read<Unsent>(UNSENT).filter(ours).map((u) => u.planId))]
export const keepChange = (planId: string, change: Change) => write(UNSENT, [...read<Unsent>(UNSENT), { household: getActiveTenant(), planId, change }])
export const dropChange = (id: string) => write(UNSENT, read<Unsent>(UNSENT).filter((u) => u.change.id !== id))
