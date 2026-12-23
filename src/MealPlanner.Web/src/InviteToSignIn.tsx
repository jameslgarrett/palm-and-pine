import { useState } from 'react'
import { api, type InvitationLink, type Member } from './api'
import { shareableOrigin } from './kitchen'
import { LinkActions } from './LinkActions'

/** "Tue, Jan 5", on this device's clock. */
const day = (time: string) => new Date(time).toLocaleDateString(undefined, { weekday: 'short', month: 'short', day: 'numeric' })

/** Under a family member's name: whether they can sign in. */
export function signInStatus(m: Member) {
  return m.signInEmail ? `Signs in as ${m.signInEmail}` : m.invitedUntil ? `Invited until ${day(m.invitedUntil)}` : 'Can’t sign in'
}

/** Part of a family member's card, for someone who can't sign in: make, share and cancel their invitation. */
export default function InviteToSignIn({ member, onChange }: { member: Member; onChange: () => Promise<void> }) {
  const [link, setLink] = useState<InvitationLink | null>(null) // only known right after making it: the server keeps no copy
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')

  async function run(action: () => Promise<InvitationLink | null>) {
    setBusy(true); setError('')
    try { setLink(await action()); await onChange() } catch { setError('That didn’t work. Please try again.') } finally { setBusy(false) }
  }
  const invite = () => run(() => api.invite(member.id))
  const replace = () => { if (confirm(`Make a new link for ${member.name}? The earlier one stops working right away.`)) invite() }
  const cancel = () => run(async () => { await api.cancelInvitation(member.id); return null })

  const row = 'block min-h-12 w-full px-4 text-left disabled:opacity-40'
  return (
    <>
      {error && <p role="alert" className="px-4 py-3 text-subhead text-red">{error}</p>}
      {!member.invitedUntil && <button type="button" onClick={invite} disabled={busy} className={`${row} text-tint`}>Invite to Sign In</button>}
      {member.invitedUntil && link && (
        <div className="space-y-2 px-4 py-3">
          <p className="text-subhead text-secondary">
            Send this link to {member.name} only. Whoever opens it first can join this household. It works once, and is shown only now.
          </p>
          <LinkActions url={`${shareableOrigin(link.lanHost)}/join#${link.token}`} title="Join us in Palm & Pine" openLabel={null} />
        </div>
      )}
      {member.invitedUntil && !link && <button type="button" onClick={replace} disabled={busy} className={`${row} text-tint`}>Make a New Link</button>}
      {member.invitedUntil && <button type="button" onClick={cancel} disabled={busy} className={`${row} text-red`}>Cancel Invitation</button>}
    </>
  )
}
