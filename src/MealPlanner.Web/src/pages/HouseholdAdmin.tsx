import { useCallback, useEffect, useState, type FormEvent } from 'react'
import { Link, useParams } from 'react-router'
import { api, HttpError, type InvitationLink, type ManagedHousehold, type ManagedMember } from '../api'
import { shortDay } from '../dates'
import { LinkToSend } from '../LinkActions'
import { MasterAdminPage } from '../MasterAdminPage'
import { startAs } from '../signedInAs'
import { Group, Note, Problem, Sheet } from '../ui'
import { useAnswer } from '../useAnswer'
import { useAuth } from '../useAuth'
import { Avatar } from './ProfileMenu'

const why = (e: unknown, otherwise: string) => (e instanceof HttpError && e.status < 500 && e.status !== 404 ? e.message : otherwise)

/** One household, for the master admin. */
export default function HouseholdAdmin() {
  return <MasterAdminPage title="Manage Household"><Loaded /></MasterAdminPage>
}

function Loaded() {
  const { id } = useParams()
  const [all, show] = useAnswer<ManagedHousehold[] | null>(null)
  const [failed, setFailed] = useState(false)
  const load = useCallback(() => show(api.households()).then(() => setFailed(false), () => setFailed(true)), [show])
  useEffect(() => { load() }, [load])

  const household = all?.find((h) => h.id === id)
  if (failed && !all) return <Problem className="px-4">Could not load this household. Reload this page to try again.</Problem>
  if (!all) return <Note>Loading…</Note>
  if (!household) return <Note>There is no such household.</Note>
  return (
    <>
      <Name key={household.name} household={household} onChange={load} />
      <section className="space-y-4">
        <h2 className="px-1 text-title font-bold">Members</h2>
        {household.members.map((m) => <MemberCard key={m.id} household={household} member={m} onChange={load} />)}
        <AddMember household={household} onChange={load} />
        {failed && <Problem className="px-4">Could not load the changes. Reload this page to see them.</Problem>}
      </section>
      <InUse household={household} onChange={load} />
    </>
  )
}

type Part = { household: ManagedHousehold; onChange: () => Promise<void> }

function Name({ household, onChange }: Part) {
  const [name, setName] = useState(household.name)
  const [error, setError] = useState('')
  async function save(e: FormEvent) {
    e.preventDefault(); setError('')
    try { await api.renameHousehold(household.id, name.trim()); await onChange() }
    catch (e) { setError(why(e, 'The name was not saved. Please try again.')) }
  }
  return (
    <Group title={<label htmlFor="household-name">Name</label>}>
      <form onSubmit={save} className="flex gap-2 p-4">
        <input id="household-name" value={name} onChange={(e) => setName(e.target.value)} maxLength={100} className="field min-w-0 flex-1 rounded-full" />
        <button type="submit" disabled={!name.trim() || name.trim() === household.name} className="btn bg-tint-fill text-white">Rename</button>
      </form>
      <Problem className="px-4 py-3">{error}</Problem>
    </Group>
  )
}

function AddMember({ household, onChange }: Part) {
  const [name, setName] = useState('')
  const [error, setError] = useState('')
  async function add(e: FormEvent) {
    e.preventDefault(); setError('')
    try { await api.addHouseholdMember(household.id, name.trim()); setName(''); await onChange() }
    catch (e) { setError(why(e, `${name.trim()} was not added. Please try again.`)) }
  }
  return (
    <form onSubmit={add} className="card flex flex-wrap gap-2 p-4">
      <input value={name} onChange={(e) => setName(e.target.value)} placeholder="Add a member" aria-label="New member’s name" maxLength={100} className="field min-w-0 flex-1 rounded-full" />
      <button type="submit" disabled={!name.trim()} className="btn bg-tint-fill text-white">Add</button>
      <Problem className="w-full">{error}</Problem>
    </form>
  )
}

function MemberCard({ household, member: m, onChange }: Part & { member: ManagedMember }) {
  const auth = useAuth()
  const [link, setLink] = useState<InvitationLink | null>(null)   // only known right after making it: the server keeps no copy
  const [busy, setBusy] = useState(false)
  const [asking, setAsking] = useState(false)
  const [error, setError] = useState('')

  async function run(work: () => Promise<unknown>, failed: string) {
    setBusy(true); setError('')
    try { await work(); await onChange() } catch (e) { setError(why(e, failed)) } finally { setBusy(false) }
  }
  const invite = () => run(async () => setLink(await api.inviteHouseholdMember(household.id, m.id)), 'No link was made. Please try again.')
  const replace = () => { if (confirm(`Make a new link for ${m.name}? The earlier one stops working right away.`)) invite() }
  const cancel = () => run(async () => { await api.cancelHouseholdInvitation(household.id, m.id); setLink(null) }, 'The invitation was not cancelled. Please try again.')
  const isLast = !!m.signInEmail && household.members.filter((other) => other.signInEmail).length === 1
  const remove = () => {
    if (confirm(`Remove ${m.name}? ${m.signInEmail ? 'They can no longer open this household. ' : ''}What the app knows about what they eat is deleted.${isLast ? ' Nobody else can sign in here, so invite somebody after this.' : ''}`))
      run(() => api.removeHouseholdMember(household.id, m.id), `${m.name} was not removed. Please try again.`)
  }

  const row = 'block min-h-12 w-full px-4 text-left disabled:opacity-40'
  const status = m.signInEmail ? `Signs in as ${m.signInEmail}` : m.invitedUntil ? `Invited until ${shortDay(m.invitedUntil)}` : 'Can’t sign in'
  return (
    <div className="card divide-y divide-line overflow-hidden">
      <div className="flex items-center gap-3 px-4 py-3">
        <Avatar initials={m.name.slice(0, 1).toUpperCase()} />
        <div className="min-w-0 flex-1">
          <h3 className="font-semibold break-words">{m.name}</h3>
          <p className="text-footnote break-words text-secondary">{status}</p>
          {m.isMasterAdmin && <p className="text-footnote text-secondary">{m.signInEmail === auth.email ? 'This is you' : 'Master admin, so nobody can sign in as them'}</p>}
        </div>
        <button type="button" onClick={remove} disabled={busy} aria-label={`Remove ${m.name}`} className="tap text-subhead text-red">Remove</button>
      </div>
      <Problem className="px-4 py-3">{error}</Problem>
      {m.accountId && <Link to={`/admin/people/${m.accountId}?household=${household.id}`} className="flex min-h-12 items-center px-4 text-tint">Edit {m.name}’s Profile</Link>}
      {m.accountId && !m.isMasterAdmin && <button type="button" onClick={() => setAsking(true)} className={`${row} text-tint`}>Sign In as {m.name}…</button>}
      {!m.accountId && !household.outOfUseSince && (
        <>
          {!m.invitedUntil && <button type="button" onClick={invite} disabled={busy} className={`${row} text-tint`}>Invite to Sign In</button>}
          {m.invitedUntil && link && (
            <div className="space-y-2 px-4 py-3">
              <p className="text-subhead text-secondary">Send this link to {m.name} only. Whoever opens it first can join this household. It works once, and is shown only now.</p>
              <LinkToSend link={link} path={`/join#${link.token}`} title="Join your household in Palm & Pine" />
            </div>
          )}
          {m.invitedUntil && !link && <button type="button" onClick={replace} disabled={busy} className={`${row} text-tint`}>Make a New Link</button>}
          {m.invitedUntil && <button type="button" onClick={cancel} disabled={busy} className={`${row} text-red`}>Cancel Invitation</button>}
        </>
      )}
      {asking && <SignInAs household={household} member={m} onClose={() => setAsking(false)} />}
    </div>
  )
}

function SignInAs({ household, member, onClose }: { household: ManagedHousehold; member: ManagedMember; onClose: () => void }) {
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  async function start() {
    setBusy(true); setError('')
    try { startAs(await api.signInAs(member.accountId!), household.subdomain) }
    catch (e) { setBusy(false); setError(why(e, 'That didn’t work. Please try again.')) }
  }
  return (
    <Sheet title={`Sign In as ${member.name}?`} onClose={onClose}>
      <div className="space-y-4 overflow-y-auto p-5 pt-2">
        <p>You see and change the app as {member.name} does. A bar at the top says whose account it is and takes you back to yours.</p>
        <ul className="list-disc space-y-1 pl-5 text-subhead text-secondary">
          <li>It ends by itself after an hour, and only this tab is signed in as them.</li>
          <li>The log says that you did this, when, and everything you change.</li>
          <li>You can’t change their password or email, make keys or links for them, or place an order.</li>
        </ul>
        {household.outOfUseSince && <p className="text-subhead">{household.name} is out of use, so you can’t open it as {member.name} either.</p>}
        <Problem>{error}</Problem>
        <button type="button" onClick={start} disabled={busy} className="btn min-h-13 w-full bg-tint-fill text-white">{busy ? 'Signing In…' : `Sign In as ${member.name}`}</button>
      </div>
    </Sheet>
  )
}

function InUse({ household, onChange }: Part) {
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)
  async function change(inUse: boolean) {
    if (!inUse && !confirm(`Take ${household.name} out of use? Nobody can open it until you put it back, and its links, reminders and Claude Desktop keys stop working. Nothing is deleted.`)) return
    setBusy(true); setError('')
    try { await api.useHousehold(household.id, inUse); await onChange() }
    catch (e) { setError(why(e, 'That didn’t work. Please try again.')) } finally { setBusy(false) }
  }
  const since = household.outOfUseSince
  return (
    <Group title="Use" footer={since ? 'Everything in it is still there. When you put it back, its members, links and keys work again.'
      : 'Out of use, nobody can open the household, also not with a link or a key. Everything in it is kept, and you can put it back at any time.'}>
      {since && <p className="px-4 py-3">Out of use since {shortDay(since)}</p>}
      <button type="button" onClick={() => change(!!since)} disabled={busy} className={`block min-h-12 w-full px-4 text-left disabled:opacity-40 ${since ? 'text-tint' : 'text-red'}`}>
        {since ? 'Put Back in Use' : 'Take Out of Use'}
      </button>
      <Problem className="px-4 py-3">{error}</Problem>
    </Group>
  )
}
