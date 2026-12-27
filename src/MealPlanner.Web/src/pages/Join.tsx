import { useEffect, useState, type ReactNode } from 'react'
import { did } from '../analytics'
import { api, setActiveTenant, type Invitation } from '../api'
import { useAuth } from '../useAuth'
import { Segmented } from '../ui'
import { useTitle } from '../useTitle'
import { SignInForm } from './Login'

/** Where an invitation link leads: sign in or make an account, see what the invitation is for, and join. */
export default function Join() {
  const { authed } = useAuth()
  const [newAccount, setNewAccount] = useState(true)
  if (authed) return <OpenInvitation />
  return (
    <Screen title="You’re Invited">
      <p className="text-center text-secondary">Someone wants to plan meals and shop with you in Palm &amp; Pine. First, sign in or create your account.</p>
      <div className="text-center">
        <Segmented label="Account" value={newAccount ? 'new' : 'existing'} onChange={(v) => setNewAccount(v === 'new')}
          options={[{ value: 'new', label: 'New Account' }, { value: 'existing', label: 'I Have One' }]} />
      </div>
      <SignInForm key={String(newAccount)} newAccount={newAccount} />
    </Screen>
  )
}

function OpenInvitation() {
  const { email, signOut } = useAuth()
  // The secret comes after the #, which browsers send to no server, so it is in no log.
  const token = window.location.hash.slice(1)
  const [invitation, setInvitation] = useState<Invitation | null>(null)
  const [problem, setProblem] = useState('')
  const [busy, setBusy] = useState(false)

  function explain(e: unknown) {
    setProblem(e instanceof Error && e.message.startsWith('404')
      ? 'This invitation no longer works. It may have been used, cancelled or replaced, or it is more than 7 days old. Ask for a new one.'
      : 'Could not reach the server. Make sure the app is running and reload this page.')
  }

  useEffect(() => {
    let current = true
    api.openInvitation(token).then((i) => { if (current) setInvitation(i) }).catch((e) => { if (current) explain(e) })
    return () => { current = false }
  }, [token])

  /** Opens the app from the start, so that everything loads for the household that was just joined. */
  function openApp() { window.location.replace('/') }

  async function join() {
    setBusy(true); setProblem('')
    try {
      const { subdomain } = await api.acceptInvitation(token)
      setActiveTenant(subdomain)
      did('household joined')
      openApp()
    } catch (e) { explain(e); setBusy(false) }
  }

  if (problem) return (
    <Screen title="Can’t Join">
      <p role="alert" className="text-center text-secondary">{problem}</p>
      <button type="button" onClick={openApp} className="btn min-h-13 w-full bg-fill">Open Palm &amp; Pine</button>
    </Screen>
  )

  if (!invitation) return <Screen title="You’re Invited"><p className="text-center text-secondary">Loading…</p></Screen>

  if (invitation.alreadyMember) return (
    <Screen title="You’re Already In">
      <p className="text-center text-secondary">
        <Strong>{email}</Strong> is already in {invitation.household}. This invitation is for {invitation.member}, and still works for them.
      </p>
      <button type="button" onClick={openApp} className="btn min-h-13 w-full bg-tint-fill text-white">Open Palm &amp; Pine</button>
      <button type="button" onClick={signOut} className="btn min-h-13 w-full bg-fill">Use Another Account</button>
    </Screen>
  )

  return (
    <Screen title={`Join ${invitation.household}?`}>
      <div className="space-y-2 text-center text-secondary">
        <p>You will join as <Strong>{invitation.member}</Strong> and can see and change this household’s recipes, plans and grocery lists.</p>
        <p>You are signed in as <Strong>{email}</Strong>.</p>
      </div>
      <div className="space-y-2">
        <button type="button" onClick={join} disabled={busy} className="btn min-h-13 w-full bg-tint-fill text-white">{busy ? 'Joining…' : 'Join'}</button>
        <button type="button" onClick={signOut} disabled={busy} className="btn min-h-13 w-full bg-fill">Use Another Account</button>
      </div>
    </Screen>
  )
}

/** A page for someone who followed a link, and may have no account: one column under the app's picture. */
export function Screen({ title, children }: { title: string; children: ReactNode }) {
  useTitle(title)
  return (
    <main className="flex min-h-svh items-center justify-center p-5">
      <div className="w-full max-w-sm space-y-6 short:space-y-3">
        <div className="space-y-3 text-center short:space-y-1">
          <img src="/favicon.svg" alt="" className="mx-auto size-20 rounded-[1.125rem] shadow-lg short:hidden" />
          <h1 className="text-large-title font-bold tracking-tight text-balance short:text-title">{title}</h1>
        </div>
        {children}
      </div>
    </main>
  )
}

export function Strong({ children }: { children: ReactNode }) {
  return <span className="font-medium break-words text-label">{children}</span>
}
