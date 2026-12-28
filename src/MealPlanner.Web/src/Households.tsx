import { useEffect, useState, type FormEvent } from 'react'
import { Link } from 'react-router'
import { api, HttpError, type InvitationLink, type ManagedHousehold } from './api'
import { Icon } from './Icon'
import { LinkToSend } from './LinkActions'
import { Group, Problem, Sheet } from './ui'
import { useAnswer } from './useAnswer'

/** "3 members, 2 can sign in" */
function people({ members }: ManagedHousehold) {
  const signIn = members.filter((m) => m.signInEmail).length
  return `${members.length === 1 ? '1 member' : `${members.length} members`}, ${signIn || 'nobody'} can sign in${signIn ? '' : ' yet'}`
}

/** Every household, for the master admin. Each one opens a page of its own. */
export function Households() {
  const [households, show] = useAnswer<ManagedHousehold[] | null>(null)
  const [error, setError] = useState('')
  const [adding, setAdding] = useState(false)
  useEffect(() => { show(api.households()).catch(() => setError('Could not load the households. Reload this page to try again.')) }, [show])

  return (
    <>
      <Group title="Households" footer="Open a household to rename it, manage who is in it, sign in as one of them, or take it out of use."
        action={<button type="button" onClick={() => setAdding(true)} className="tap text-subhead font-medium text-tint">Add Household</button>}>
        {!households && !error && <p className="px-4 py-3 text-subhead text-secondary">Loading…</p>}
        {households?.map((h) => (
          <Link key={h.id} to={`/admin/households/${h.id}`} className="flex min-h-13 items-center gap-3 px-4 py-2">
            <Icon name="house" className="size-6 shrink-0 text-tint" />
            <span className="min-w-0 flex-1">
              <span className="block font-medium break-words">{h.name}</span>
              <span className="block text-footnote text-secondary">{people(h)}</span>
            </span>
            {h.outOfUseSince && <span className="shrink-0 rounded-full bg-fill px-3 py-1 text-footnote font-medium">Out of Use</span>}
            <Icon name="right" className="size-4 shrink-0 text-secondary" />
          </Link>
        ))}
        <Problem className="px-4 py-3">{error}</Problem>
      </Group>
      {adding && <AddHousehold onAdded={() => show(api.households()).catch(() => {})} onClose={() => setAdding(false)} />}
    </>
  )
}

function AddHousehold({ onAdded, onClose }: { onAdded: () => void; onClose: () => void }) {
  const [name, setName] = useState('')
  const [member, setMember] = useState('')
  const [link, setLink] = useState<InvitationLink | null>(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')

  async function add(e: FormEvent) {
    e.preventDefault()
    setBusy(true); setError('')
    try { setLink(await api.addHousehold(name.trim(), member.trim())); onAdded() }
    catch (e) { setError(e instanceof HttpError && e.status < 500 ? e.message : 'The household was not added. Please try again.') }
    finally { setBusy(false) }
  }

  if (link) return (
    <Sheet title={`${name.trim()} Is Ready`} onClose={onClose} closeOnBackdrop={false}>
      <div className="space-y-3 overflow-y-auto p-5 pt-2">
        <p className="text-subhead text-secondary">
          Send this link to {member.trim()} only. Whoever opens it first can join the household. It works once, for a week, and is shown only now.
        </p>
        <LinkToSend link={link} path={`/join#${link.token}`} title="Join your household in Palm & Pine" />
        <button type="button" onClick={onClose} className="btn min-h-13 w-full bg-tint-fill text-white">Done</button>
      </div>
    </Sheet>
  )
  return (
    <Sheet title="Add a Household" onClose={onClose}>
      <form onSubmit={add} className="space-y-4 overflow-y-auto p-5 pt-2">
        <label className="block space-y-1"><span className="text-subhead font-medium">Name of the Household</span>
          <input value={name} onChange={(e) => setName(e.target.value)} placeholder="The Example Family" maxLength={100} autoFocus required className="field" /></label>
        <label className="block space-y-1"><span className="text-subhead font-medium">First Person in It</span>
          <input value={member} onChange={(e) => setMember(e.target.value)} placeholder="Alex" maxLength={100} autoComplete="off" required className="field" /></label>
        <p className="text-footnote text-secondary">You get a link for this person to join with. They can invite the others themselves. The household starts without recipes.</p>
        <Problem>{error}</Problem>
        <button type="submit" disabled={busy || !name.trim() || !member.trim()} className="btn min-h-13 w-full bg-tint-fill text-white">{busy ? 'Adding…' : 'Add Household'}</button>
      </form>
    </Sheet>
  )
}
