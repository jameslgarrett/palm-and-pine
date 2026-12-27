import { useCallback, useEffect, useState } from 'react'
import { api, setActiveTenant, type Member } from '../api'
import { useAuth } from '../useAuth'
import { dayLabel, shortDay } from '../dates'
import { Icon } from '../Icon'
import InviteToSignIn from '../InviteToSignIn'
import { DrinkFields, WordsField as Field } from '../preferences'
import { csv, parseCsv } from '../words'
import { Avatar } from './ProfileMenu'
import { useAnswer } from '../useAnswer'

export default function FamilyMembers() {
  const [members, show] = useAnswer<Member[]>([])
  const [newName, setNewName] = useState('')
  const [busy, setBusy] = useState(false)

  const load = useCallback(() => show(api.members()), [show])
  useEffect(() => { load() }, [load])

  async function add() {
    if (!newName.trim()) return
    setBusy(true)
    try {
      await api.addMember({ name: newName.trim(), likes: [], dislikes: [], dietaryRestrictions: [] })
      setNewName('')
      await load()
    } finally {
      setBusy(false)
    }
  }

  return (
    <section className="space-y-4">
      <div className="px-1">
        <h2 className="text-title font-bold">Family Members</h2>
        <p className="text-subhead text-secondary">Each person’s preferences apply only on the days they’re home. Invite someone to let them sign in.</p>
      </div>
      {members.map((m) => (
        <MemberCard key={m.id} member={m} onChange={load} />
      ))}
      <form onSubmit={(e) => { e.preventDefault(); add() }} className="card flex gap-2 p-4">
        <input value={newName} onChange={(e) => setNewName(e.target.value)} placeholder="Add a family member" aria-label="New family member’s name" className="field min-w-0 flex-1 rounded-full" />
        <button type="submit" disabled={busy || !newName.trim()} className="btn bg-tint-fill text-white">Add</button>
      </form>
    </section>
  )
}

/** Under a family member's name: whether they can sign in. */
function signInStatus(m: Member) {
  return m.signInEmail ? `Signs in as ${m.signInEmail}` : m.invitedUntil ? `Invited until ${shortDay(m.invitedUntil)}` : 'Can’t sign in'
}

function MemberCard({ member, onChange }: { member: Member; onChange: () => Promise<void> }) {
  const auth = useAuth()
  const [likes, setLikes] = useState(csv(member.likes))
  const [dislikes, setDislikes] = useState(csv(member.dislikes))
  const [restr, setRestr] = useState(csv(member.dietaryRestrictions))
  const [ofAge, setOfAge] = useState(member.isOfDrinkingAge)
  const [drinkNotes, setDrinkNotes] = useState(member.drinkNotes)
  const [away, setAway] = useState('')
  const [saved, setSaved] = useState(false)
  const [error, setError] = useState('')

  async function save() {
    await api.updateMember(member.id, {
      name: member.name, email: member.email,
      likes: parseCsv(likes), dislikes: parseCsv(dislikes), dietaryRestrictions: parseCsv(restr),
      isOfDrinkingAge: ofAge, drinkNotes,
    })
    setSaved(true)
    setTimeout(() => setSaved(false), 1500)
  }
  async function remove() {
    const self = !!member.signInEmail && member.signInEmail === auth.email
    if (!confirm(self ? 'Remove yourself? You can no longer open this household, unless a member invites you again.'
      : member.signInEmail ? `Remove ${member.name}? They can no longer open this household.`
      : `Remove ${member.name}?`)) return
    setError('')
    try {
      await api.deleteMember(member.id)
      if (self) { setActiveTenant(''); window.location.replace('/') } // opens another household of theirs, if there is one
      else await onChange()
    } catch (e) {
      setError(e instanceof Error && e.message.startsWith('409')
        ? `${member.name} is the only one who can sign in to this household. Invite someone else first.`
        : `Could not remove ${member.name}.`)
    }
  }
  async function addAway() {
    if (!away) return
    await api.addAway(member.id, away)
    setAway('')
    onChange()
  }

  return (
    <div className="card divide-y divide-line overflow-hidden">
      <div className="flex items-center gap-3 px-4 py-3">
        <Avatar initials={member.name.slice(0, 1).toUpperCase()} />
        <div className="min-w-0 flex-1">
          <h3 className="font-semibold">{member.name}</h3>
          <p className="text-footnote break-words text-secondary">{signInStatus(member)}</p>
        </div>
        <button type="button" onClick={remove} aria-label={`Remove ${member.name}`} className="tap text-subhead text-red">Remove</button>
      </div>
      {error && <p role="alert" className="px-4 py-3 text-subhead text-red">{error}</p>}
      {!member.signInEmail && <InviteToSignIn member={member} onChange={onChange} />}
      <Field label="Likes" value={likes} onChange={setLikes} />
      <Field label="Dislikes" value={dislikes} onChange={setDislikes} />
      <Field label="Dietary Restrictions" value={restr} onChange={setRestr} />
      <DrinkFields who={member.name} ofAge={ofAge} onOfAge={setOfAge} notes={drinkNotes} onNotes={setDrinkNotes} />

      <div className="space-y-2 px-4 py-3">
        <div className="text-footnote font-semibold text-secondary">Away Days</div>
        <div className="flex flex-wrap items-center gap-2">
          {member.awayDays.length === 0 && <span className="text-subhead text-secondary">None</span>}
          {member.awayDays.map((d) => (
            <span key={d} className="inline-flex items-center rounded-full bg-fill pl-4 text-subhead">
              {dayLabel(d)}
              <button type="button" onClick={async () => { await api.removeAway(member.id, d); onChange() }} aria-label={`Remove away day ${dayLabel(d)}`} className="icon-btn text-secondary"><Icon name="x" className="size-4" /></button>
            </span>
          ))}
        </div>
        <div className="flex flex-wrap gap-2">
          <input type="date" aria-label={`Away day for ${member.name}`} value={away} onChange={(e) => setAway(e.target.value)} className="field w-auto rounded-full" />
          <button type="button" onClick={addAway} disabled={!away} className="btn px-3 text-tint">Add Away Day</button>
        </div>
      </div>

      <button type="button" onClick={save} className="block min-h-12 w-full px-4 text-left font-medium text-tint">
        {saved ? `Saved ${member.name}` : `Save ${member.name}`}
      </button>
    </div>
  )
}
