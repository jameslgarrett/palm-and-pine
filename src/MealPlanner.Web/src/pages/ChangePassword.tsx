import { useState, type FormEvent } from 'react'
import { changePassword } from '../api'
import { useAuth } from '../useAuth'
import { PASSWORD_RULES, refusalText } from '../passwords'
import { Spinner } from '../Spinner'
import { Group } from '../ui'

export default function ChangePassword() {
  const { email } = useAuth()
  const [current, setCurrent] = useState('')
  const [next, setNext] = useState('')
  const [again, setAgain] = useState('')
  const [busy, setBusy] = useState(false)
  const [changed, setChanged] = useState(false)
  const [err, setErr] = useState('')

  async function submit(e: FormEvent) {
    e.preventDefault()
    setChanged(false); setErr('')
    if (next !== again) { setErr('The two new passwords are not the same.'); return }
    setBusy(true)
    try {
      await changePassword(current, next)
      setCurrent(''); setNext(''); setAgain('')
      setChanged(true)
    } catch (e) {
      setErr(refusalText(e))
    } finally { setBusy(false) }
  }

  return (
    <form onSubmit={submit} className="space-y-2">
      <Group title="Change Password" footer={PASSWORD_RULES}>
        {/* Tells a password manager which account this is about. */}
        <input type="text" autoComplete="username" value={email ?? ''} readOnly hidden />
        <input type="password" aria-label="Current Password" placeholder="Current Password" autoComplete="current-password" required
          value={current} onChange={(e) => setCurrent(e.target.value)} className="row-field" />
        <input type="password" aria-label="New Password" placeholder="New Password" autoComplete="new-password" required
          value={next} onChange={(e) => setNext(e.target.value)} className="row-field" />
        <input type="password" aria-label="New Password Again" placeholder="New Password Again" autoComplete="new-password" required
          value={again} onChange={(e) => setAgain(e.target.value)} className="row-field" />
      </Group>
      <button type="submit" disabled={busy} className="btn min-h-13 w-full bg-fill text-tint">{busy && <Spinner />}{busy ? 'Changing…' : 'Change Password'}</button>
      <p role="status" className="text-center text-subhead text-green">
        {changed && 'Password changed. Your other devices are signed out within an hour.'}
      </p>
      {err && <p role="alert" className="text-center text-subhead text-red">{err}</p>}
    </form>
  )
}
