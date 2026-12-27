import { useEffect, useState } from 'react'
import { api, type GuestOf as Hosts } from './api'
import { Group } from './ui'
import { useAnswer } from './useAnswer'

/** The households that cook to this person's own profile when they come for dinner, and the way to stop that. Nothing without any. */
export default function GuestOf() {
  const [hosts, show] = useAnswer<Hosts[]>([])
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')

  useEffect(() => { show(api.guestOf()).catch(() => setError('Could not load where you are a dinner guest. Reload this page to try again.')) }, [show])

  async function stop(h: Hosts) {
    setBusy(true); setError('')
    try { await api.stopBeingGuestOf(h.id); await show(api.guestOf()) }
    catch { setError('That didn’t work. Please try again.') } finally { setBusy(false) }
  }

  if (hosts.length === 0 && !error) return null
  return (
    <Group title="Dinner Guest At" footer="They see what you like, dislike and can’t eat, and what you drink, and go by it when you come for dinner.">
      {hosts.map((h) => (
        <div key={h.id} className="flex min-h-12 items-center gap-3 px-4">
          <span className="min-w-0 flex-1 break-words py-2">{h.household}</span>
          <button type="button" onClick={() => stop(h)} disabled={busy} aria-label={`Stop using my profile at ${h.household}`} className="tap text-subhead text-red">Stop</button>
        </div>
      ))}
      {error && <p role="alert" className="px-4 py-3 text-subhead text-red">{error}</p>}
    </Group>
  )
}
