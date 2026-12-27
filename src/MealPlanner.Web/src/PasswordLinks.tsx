import { useState, type FormEvent } from 'react'
import { api, HttpError } from './api'
import { shareableOrigin } from './kitchen'
import { LinkActions } from './LinkActions'
import { Group } from './ui'

/** The master admin helps somebody who forgot their password. The app sends no email, so the admin hands the link over. */
export function PasswordLinks() {
  const [email, setEmail] = useState('')
  const [link, setLink] = useState<{ email: string; url: string } | null>(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')

  async function make(e: FormEvent) {
    e.preventDefault()
    setBusy(true); setError(''); setLink(null)
    try {
      const made = await api.makePasswordLink(email.trim())
      setLink({ email: email.trim(), url: `${shareableOrigin(made.lanHost)}/new-password#${made.token}` })
      setEmail('')
    } catch (e) { setError(e instanceof HttpError && e.status < 500 ? e.message : 'Could not make a link. Please try again.') }
    finally { setBusy(false) }
  }

  return (
    <Group title="Forgotten Password" footer="Makes a link to choose a new password. It works once, for a day. Whoever has it can open the account, so send it only to the person it is for.">
      <form onSubmit={make} className="flex gap-2 p-4">
        <input type="email" value={email} onChange={(e) => setEmail(e.target.value)} placeholder="Their email" aria-label="Email they sign in with" autoComplete="off" required className="field min-w-0 flex-1 rounded-full" />
        <button type="submit" disabled={busy || !email.trim()} className="btn bg-tint-fill text-white">Make Link</button>
      </form>
      {error && <p role="alert" className="px-4 py-3 text-subhead text-red">{error}</p>}
      {link && (
        <div className="space-y-2 p-4">
          <p className="font-medium break-words">For {link.email}</p>
          <LinkActions url={link.url} title="Choose a new password for Palm & Pine" openLabel={null} />
        </div>
      )}
    </Group>
  )
}
