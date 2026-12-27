import { useEffect, useState } from 'react'
import { api, type KitchenLink } from './api'
import { kitchenUrl } from './kitchen'
import { LinkActions } from './LinkActions'
import { Group } from './ui'
import { useAnswer } from './useAnswer'

// Household settings card: turn the kitchen link on or off, and what to do with it on Apple HomeView.
export default function HomeViewSettings() {
  const [link, show] = useAnswer<KitchenLink | null>(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')

  useEffect(() => { show(api.kitchenLink()).catch(() => setError('Could not load the kitchen link.')) }, [show])

  async function run(action: () => Promise<KitchenLink>) {
    setBusy(true); setError('')
    try { await show(action()) } catch { setError('That didn’t work. Please try again.') } finally { setBusy(false) }
  }
  const turnOn = () => run(api.createKitchenLink)
  const replace = () => {
    if (confirm('Replace the kitchen link? The current one stops working right away, including pinned pages and calendar subscriptions.')) run(api.createKitchenLink)
  }
  const turnOff = () => {
    if (confirm('Turn off the kitchen link? Pinned pages and calendar subscriptions will stop working.'))
      run(async () => { await api.deleteKitchenLink(); return { token: null, lanHost: link?.lanHost ?? null } })
  }

  return (
    <Group title="Apple HomeView">
      {error && <p role="alert" className="px-4 py-3 text-subhead text-red">{error}</p>}
      {link && !link.token && (
        <div className="space-y-3 p-4">
          <p className="text-subhead text-secondary">
            Cook step by step on HomeView, with tonight’s dinner always one tap away. This creates a private link that opens
            your recipes, meal calendar and grocery list without signing in, so only share it with people you trust.
          </p>
          <button type="button" onClick={turnOn} disabled={busy} className="btn bg-tint-fill text-white">Turn On Kitchen Link</button>
        </div>
      )}
      {link?.token && (
        <>
          <div className="space-y-2 p-4">
            <h3 className="font-semibold">Tonight’s Dinner</h3>
            <p className="text-subhead text-secondary">
              Open this in Safari on your iPhone and hold it near HomeView. In Safari on HomeView, tap the address field, then Pin to keep it handy.
            </p>
            <LinkActions url={kitchenUrl(link)} title="Tonight’s dinner" openLabel="Open Tonight" />
          </div>
          <div className="space-y-2 p-4">
            <h3 className="font-semibold">Meal Calendar</h3>
            <p className="text-subhead text-secondary">Subscribe on your iPhone to see meals in Calendar and ask Siri what’s planned.</p>
            <a href={kitchenUrl(link, '/meals.ics').replace(/^https?:/, 'webcal:')} className="btn bg-fill text-subhead">Subscribe to Meals</a>
          </div>
          <div className="space-y-2 p-4">
            <h3 className="font-semibold">Grocery List for Reminders</h3>
            <p className="text-subhead text-secondary">One item per line, for an Apple Shortcut that adds each one to Reminders.</p>
            <LinkActions url={kitchenUrl(link, '/groceries.txt')} title="Grocery list" openLabel="Open List" />
          </div>
          <button type="button" onClick={replace} disabled={busy} className="block min-h-12 w-full px-4 text-left text-tint disabled:opacity-40">Replace Link</button>
          <button type="button" onClick={turnOff} disabled={busy} className="block min-h-12 w-full px-4 text-left text-red disabled:opacity-40">Turn Off Kitchen Link</button>
        </>
      )}
    </Group>
  )
}
