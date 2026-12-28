import { useEffect, useState } from 'react'
import { did } from '../analytics'
import { login, register, ssoProviders } from '../api'
import { useAuth } from '../useAuth'
import { PASSWORD_RULES, refusalText } from '../passwords'

export default function Login() {
  const [providers, setProviders] = useState<string[]>([])

  useEffect(() => {
    ssoProviders().then(setProviders)
  }, [])

  return (
    <main className="flex min-h-svh items-center justify-center p-5">
      <div className="w-full max-w-sm space-y-6 short:space-y-3">
        <div className="space-y-3 text-center short:space-y-1">
          <img src="/favicon.svg" alt="" className="mx-auto size-20 rounded-[1.125rem] shadow-lg short:hidden" />
          <h1 className="text-large-title font-bold tracking-tight short:text-title">Palm &amp; Pine</h1>
        </div>

        <SignInForm />

        <details className="text-center text-subhead text-secondary">
          <summary className="tap inline-block cursor-pointer list-none text-tint">Forgot Your Password?</summary>
          <p className="pt-2">
            Ask the person who runs this app for a link to choose a new one. They make it under Master Admin. If that’s you, use
            Reset a Password in the Aspire dashboard.
          </p>
        </details>

        {providers.length > 0 && (
          <div className="space-y-2">
            <p className="text-center text-footnote text-secondary">or continue with</p>
            {providers.map((p) => (
              <a key={p} href={`/auth/external/${p.toLowerCase()}?returnUrl=/`} className="btn w-full bg-fill">{p}</a>
            ))}
          </div>
        )}
      </div>
    </main>
  )
}

/** The secret of an invitation can be old, used or replaced by a newer one. */
export const INVITATION_OVER = 'This invitation no longer works. It may have been used, cancelled or replaced, or it is more than 7 days old. Ask for a new one.'

/** Signs someone in. With an invitation it makes a new account first, which nobody can do without one. */
export function SignInForm({ invitation }: { invitation?: string }) {
  const newAccount = invitation !== undefined
  const auth = useAuth()
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)

  async function submit(e: React.FormEvent) {
    e.preventDefault()
    setBusy(true)
    setError('')
    try {
      if (newAccount) {
        try { await register(email, password, invitation) } catch (e) {
          setError(e instanceof Error && e.message.startsWith('403') ? INVITATION_OVER : refusalText(e))
          return
        }
        did('signed up')
      }
      await login(email, password)
      await auth.refresh()
    } catch (e) {
      const why = e instanceof Error ? e.message : ''
      setError(why === 'invalid' ? 'Invalid email or password.'
        : why === 'too many' ? 'Too many wrong passwords from your network. Wait five minutes, then try again.'
        : 'Could not reach the server. Make sure the app is running and reload this page.')
    } finally {
      setBusy(false)
    }
  }

  const label = newAccount ? 'Create Account' : 'Sign In'
  return (
    <form onSubmit={submit} className="space-y-4 short:space-y-3">
      <div className="card divide-y divide-line overflow-hidden">
        <input type="email" aria-label="Email" autoComplete="username" value={email} onChange={(e) => setEmail(e.target.value)} placeholder="Email" required className="row-field" />
        <input type="password" aria-label="Password" autoComplete={newAccount ? 'new-password' : 'current-password'} value={password} onChange={(e) => setPassword(e.target.value)} placeholder="Password" required className="row-field" />
      </div>
      {newAccount && <p className="px-4 text-footnote text-secondary">{PASSWORD_RULES}</p>}
      {error && <p role="alert" className="text-center text-subhead text-red">{error}</p>}
      <button type="submit" disabled={busy} className="btn min-h-13 w-full bg-tint-fill text-white">{busy ? (newAccount ? 'Creating Account…' : 'Signing In…') : label}</button>
    </form>
  )
}
