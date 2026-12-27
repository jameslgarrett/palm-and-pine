import { useEffect, useState } from 'react'
import { api, HttpError } from './api'
import { useAuth } from './useAuth'
import { deviceId } from './notificationDevice'
import { notificationState, turnOffNotifications, turnOnNotifications, type NotificationState } from './notifications'
import { Spinner } from './Spinner'
import { Group } from './ui'
import { useAnswer } from './useAnswer'

const WHY_NOT: Partial<Record<NotificationState, string>> = {
  insecure: 'Notifications need an address that starts with https://. Open Palm & Pine at that address to turn them on.',
  homeScreen: 'Add Palm & Pine to your Home Screen first: tap Share, then Add to Home Screen. Then open it from there.',
  unsupported: 'This browser can’t show notifications.',
  blocked: 'Notifications are blocked. Allow them for this site in the settings of your browser or phone.',
}

// Profile card: whether this phone or browser is told about things while the app is closed.
export default function NotificationSettings() {
  const { isAdmin } = useAuth()
  const [state, show] = useAnswer<NotificationState | undefined>(undefined)
  const [busy, setBusy] = useState(false)
  const [note, setNote] = useState('')
  const [error, setError] = useState('')

  useEffect(() => { show(notificationState()).catch(() => setError('Could not check this device. Reload this page to try again.')) }, [show])

  async function run(action: () => Promise<unknown>, done = '') {
    setBusy(true); setNote(''); setError('')
    try { await action(); setNote(done) }
    catch (e) { setError(e instanceof HttpError && e.status === 502 ? e.message : 'That didn’t work. Please try again.') }
    finally { setBusy(false) }
  }
  const test = () => run(() => api.testNotification(deviceId()!), 'Sent. It should be here in a moment.')

  return (
    <Group title="Notifications" footer="Only for this device. Turn them on again on each phone or computer you use.">
      <p className="px-4 py-3 text-subhead text-secondary">
        Hear from Palm & Pine when a week you asked for is planned{isAdmin ? ', ' : ', and '}when someone sends a week to the
        household for review{isAdmin && ', and when the daily backup keeps failing'}.
      </p>
      {state && WHY_NOT[state] && <p className="px-4 py-3">{WHY_NOT[state]}</p>}
      {state === 'off' && (
        <div className="p-4"><button type="button" onClick={() => run(() => show(turnOnNotifications()))} disabled={busy} className="btn w-full bg-tint-fill text-white">{busy && <Spinner />}Turn On Notifications</button></div>
      )}
      {state === 'on' && (
        <>
          <div className="flex min-h-13 items-center justify-between px-4"><span>This Device</span><span className="text-secondary">On</span></div>
          <button type="button" onClick={test} disabled={busy} className="block min-h-12 w-full px-4 text-left text-tint">Send a Test</button>
          <button type="button" onClick={() => run(() => show(turnOffNotifications()))} disabled={busy} className="block min-h-12 w-full px-4 text-left text-red">Turn Off</button>
        </>
      )}
      {note && <p role="status" className="px-4 py-3 text-subhead text-green">{note}</p>}
      {error && <p role="alert" className="px-4 py-3 text-subhead text-red">{error}</p>}
    </Group>
  )
}
