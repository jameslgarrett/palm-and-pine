import { useCallback, useEffect, useState } from 'react'
import { useByAisle } from '../aisles'
import { api, type ShoppingList } from '../api'
import { PrintActions } from '../PrintActions'
import { thisWeek, weekRange } from '../dates'
import { GroceryList } from '../GroceryList'
import { keptLists, type ListPlan } from '../keptGroceries'
import { isUnreachable, orKept } from '../offline'
import { NoConnection, Note, Page } from '../ui'
import { WeekBar } from '../WeekBar'

// The GROCERY LIST of any week. Lists can be viewed and shopped for any week; ordering (separate, on /order) is restricted
// to ~1 week out. Without a connection it has the lists that this phone kept.
export default function ReviewGroceries() {
  const [week, setWeek] = useState('')
  const [loaded, setLoaded] = useState<{ week: string; plan?: ListPlan; list?: ShoppingList; unreachable?: boolean }>()   // together, so the page never mixes two weeks
  const [loads, setLoads] = useState(1)
  const [byAisle, setByAisle] = useByAisle()
  const plan = loaded && loaded.week === week ? loaded.plan : undefined   // gone as soon as the week changes
  const loading = !week || loaded?.week !== week

  // Open on the latest plan's week, then allow navigating to any week.
  useEffect(() => {
    let ignore = false
    orKept(api.currentPlan().then((p) => p?.weekStart), keptLists()[0]?.plan.weekStart)
      .catch(() => undefined)
      .then((latest) => { if (!ignore) setWeek(latest ?? thisWeek()) })
    return () => { ignore = true }
  }, [])
  useEffect(() => {
    if (!week) return
    let ignore = false
    async function ask(): Promise<{ plan?: ListPlan; list?: ShoppingList }> {
      const plan = await api.planByWeek(week)
      return { plan, list: plan && await api.shoppingList(plan.id) }
    }
    const kept = keptLists().find((k) => k.plan.weekStart === week)
    orKept(ask(), kept && { plan: kept.plan })
      .catch((e) => ({ unreachable: isUnreachable(e) }))
      .then((answer) => { if (!ignore) setLoaded({ week, ...answer }) })
    return () => { ignore = true }
  }, [week, loads])
  const loadAgain = useCallback(() => setLoads((n) => n + 1), [])

  return (
    <Page title="Groceries" subtitle={week && weekRange(week)}
      actions={plan && <PrintActions printPath={`/print/grocery/${plan.id}${byAisle ? '?by=aisle' : ''}`} onPdf={() => api.groceryPdf(plan.id, byAisle)} label="grocery list" />}>
      {week && <WeekBar week={week} onChange={setWeek} />}

      {loading ? <Note>Loading…</Note> : loaded?.unreachable ? (
        <NoConnection onTryAgain={loadAgain}>The list of this week isn’t on this device.</NoConnection>
      ) : !plan ? (
        <Note>No plan for this week. Choose another week, or plan one in This Week.</Note>
      ) : <GroceryList key={plan.id} plan={plan} first={loaded?.list} byAisle={byAisle} onByAisle={setByAisle} onGone={loadAgain} />}
    </Page>
  )
}
