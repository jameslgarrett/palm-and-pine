import { useEffect, useState, type FormEvent } from 'react'
import { api, HttpError, login, resetPassword } from '../api'
import { PASSWORD_RULES, refusalText } from '../passwords'
import { Screen, Strong } from './Join'

const NO_LONGER_WORKS = 'This link no longer works. It may have been used or replaced, or it is more than a day old. Ask for a new one.'
const isGone = (e: unknown) => e instanceof HttpError && e.status === 404

/** Where a link for a forgotten password leads: choose a new one, and be signed in with it. */
export default function NewPassword() {
  // The secret comes after the #, which browsers send to no server, so it is in no log.
  const token = window.location.hash.slice(1)
  const [email, setEmail] = useState<string | null>(null)
  const [next, setNext] = useState('')
  const [again, setAgain] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [problem, setProblem] = useState('')

  useEffect(() => {
    let current = true
    api.openPasswordLink(token).then((link) => { if (current) setEmail(link.email) })
      .catch((e) => { if (current) setProblem(isGone(e) ? NO_LONGER_WORKS : 'Could not reach the server. Make sure the app is running and reload this page.') })
    return () => { current = false }
  }, [token])

  /** Opens the app from the start, because somebody else may have been signed in on this device. */
  function openApp() { window.location.replace('/') }

  async function submit(e: FormEvent) {
    e.preventDefault()
    if (!email) return
    if (next !== again) { setError('The two passwords are not the same.'); return }
    setBusy(true); setError('')
    try { await resetPassword(token, next) }
    catch (e) {
      if (isGone(e)) setProblem(NO_LONGER_WORKS)
      else setError(refusalText(e))
      setBusy(false)
      return
    }
    await login(email, next).catch(() => {})   // the password is changed, so at worst the sign-in page comes
    openApp()
  }

  if (problem) return (
    <Screen title="Can’t Continue">
      <p role="alert" className="text-center text-secondary">{problem}</p>
      <button type="button" onClick={openApp} className="btn min-h-13 w-full bg-fill">Open Palm &amp; Pine</button>
    </Screen>
  )
  if (!email) return <Screen title="New Password"><p className="text-center text-secondary">Loading…</p></Screen>

  return (
    <Screen title="New Password">
      <p className="text-center text-secondary">Choose a new password for <Strong>{email}</Strong>.</p>
      <form onSubmit={submit} className="space-y-4 short:space-y-3">
        <div className="card divide-y divide-line overflow-hidden">
          {/* Tells a password manager which account this is about. */}
          <input type="text" autoComplete="username" value={email} readOnly hidden />
          <input type="password" aria-label="New Password" placeholder="New Password" autoComplete="new-password" required
            value={next} onChange={(e) => setNext(e.target.value)} className="row-field" />
          <input type="password" aria-label="New Password Again" placeholder="New Password Again" autoComplete="new-password" required
            value={again} onChange={(e) => setAgain(e.target.value)} className="row-field" />
        </div>
        <p className="px-4 text-footnote text-secondary">{PASSWORD_RULES}</p>
        {error && <p role="alert" className="text-center text-subhead text-red">{error}</p>}
        <button type="submit" disabled={busy} className="btn min-h-13 w-full bg-tint-fill text-white">{busy ? 'Saving…' : 'Save and Sign In'}</button>
      </form>
    </Screen>
  )
}
