import { useEffect, useState } from 'react'
import { useParams, useSearchParams } from 'react-router'
import { partsOf } from '../../aisles'
import { api, type Plan, type ShoppingList } from '../../api'
import { useAutoPrint } from './printUtils'

const Box = () => <span className="inline-block w-4 h-4 border-2 border-stone-500 rounded-[3px] mr-2 align-text-bottom shrink-0" />

// Printable grocery checklist — an empty checkbox beside every item to buy, so
// you can tick things off in the aisle. With ?by=aisle in the order of the aisles. Opened in a new window and auto-printed.
export default function PrintGrocery() {
  const { id } = useParams()
  const byAisle = useSearchParams()[0].get('by') === 'aisle'
  const [plan, setPlan] = useState<Plan | null>(null)
  const [list, setList] = useState<ShoppingList | null>(null)
  const [error, setError] = useState('')

  useEffect(() => {
    if (!id) return
    let cancelled = false
    ;(async () => {
      try {
        const [p, l] = await Promise.all([api.plan(id), api.shoppingList(id)])
        if (cancelled) return
        setPlan(p); setList(l)
      } catch {
        if (!cancelled) setError('Could not load this grocery list. Check your connection and that you are signed in, and reload this page.')
      }
    })()
    return () => { cancelled = true }
  }, [id])

  useAutoPrint(!!plan && !!list && !error)

  if (error) return <div data-paper className="p-8 text-stone-600">{error}</div>
  if (!plan || !list) return <div data-paper className="p-8 text-stone-400">Preparing print view…</div>

  const have = list.grouped.flatMap((s) => s.categories.flatMap((c) => c.items.filter((i) => i.alreadyHave).map((i) => i.name)))

  return (
    <div data-paper className="mx-auto max-w-3xl p-8 text-stone-900 print:p-0">
      <header className="mb-4">
        <h1 className="text-3xl font-bold">Grocery List</h1>
        <div className="text-stone-500">Week of {plan.weekStart}</div>
      </header>

      <div className="columns-2 gap-8">
        {list.grouped.map((store) => (
          <section key={store.store} className="mb-4 break-inside-avoid">
            <h2 className="font-bold border-b border-stone-300 pb-0.5 mb-1">{store.store}</h2>
            {partsOf(store, byAisle).map((part) => {
              const toBuy = part.items.filter((i) => !i.alreadyHave)
              if (toBuy.length === 0) return null
              return (
                <div key={part.key} className="mb-2 break-inside-avoid">
                  <div className="text-xs uppercase tracking-wide text-stone-500">{part.title}</div>
                  <ul>
                    {toBuy.map((it, i) => (
                      <li key={i} className="flex items-start py-0.5 text-sm">
                        <Box />
                        <span>
                          {it.name}{it.amount ? <span className="text-stone-500"> · {it.amount}</span> : null}
                          {!it.storeBrand && <span className="text-[10px] text-stone-400"> (name-brand)</span>}
                          {it.atHome && <span className="text-stone-500"> ({it.atHome} at home)</span>}
                        </span>
                      </li>
                    ))}
                  </ul>
                </div>
              )
            })}
          </section>
        ))}
      </div>

      {have.length > 0 && (
        <div className="mt-4 pt-3 border-t border-stone-200 text-sm text-stone-400">
          <span className="font-medium">Already have (skip):</span> {have.join(', ')}
        </div>
      )}
    </div>
  )
}
