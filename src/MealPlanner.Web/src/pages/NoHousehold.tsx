import { useState } from 'react'
import { useAuth } from '../useAuth'
import { useTitle } from '../useTitle'

/** For a signed-in account that belongs to no household. Without one there is nothing to show, and nothing to save to. */
export default function NoHousehold() {
  const { email, retry, signOut } = useAuth()
  const [busy, setBusy] = useState(false)
  useTitle('You’re Not in a Household')

  async function checkAgain() {
    setBusy(true)
    try { await retry() } finally { setBusy(false) }
  }

  return (
    <main className="flex min-h-svh items-center justify-center p-5">
      <div className="w-full max-w-sm space-y-6 text-center short:space-y-3">
        <img src="/favicon.svg" alt="" className="mx-auto size-20 rounded-[1.125rem] shadow-lg short:hidden" />
        <div className="space-y-2">
          <h1 className="text-large-title font-bold tracking-tight text-balance short:text-title">You’re Not in a Household</h1>
          <p className="text-secondary">
            You are signed in as <span className="font-medium break-words text-label">{email}</span>. Recipes, plans and grocery lists
            belong to a household, and only its members can see them.
          </p>
          <p className="text-secondary">
            Ask a member to invite you: in Household, under Family Members, they tap Invite to Sign In and send you the link.
          </p>
        </div>
        <div className="space-y-2">
          <button type="button" onClick={checkAgain} disabled={busy} className="btn min-h-13 w-full bg-tint-fill text-white">{busy ? 'Checking…' : 'Check Again'}</button>
          <button type="button" onClick={signOut} className="btn min-h-13 w-full bg-fill">Sign Out</button>
        </div>
      </div>
    </main>
  )
}
