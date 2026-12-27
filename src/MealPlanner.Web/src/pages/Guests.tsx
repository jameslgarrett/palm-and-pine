import { useCallback, useEffect, useState } from 'react'
import { Link } from 'react-router'
import { api, type Guest, type InvitationLink } from '../api'
import { dayLabel } from '../dates'
import { Icon } from '../Icon'
import { shareableOrigin } from '../kitchen'
import { LinkActions } from '../LinkActions'
import { DrinkFields, PreferencesSummary, WordsField } from '../preferences'
import { csv, parseCsv } from '../words'
import { Note, Page } from '../ui'
import { useAnswer } from '../useAnswer'
import { Avatar } from './ProfileMenu'

/** "Tue, Jan 5", on this device's clock. */
const day = (time: string) => new Date(time).toLocaleDateString(undefined, { weekday: 'short', month: 'short', day: 'numeric' })

/** The people this household has over for dinner: the evenings they come, what they eat, and the link each one gets. */
export default function Guests() {
  const [guests, show] = useAnswer<Guest[] | null>(null)
  const [newName, setNewName] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')

  const load = useCallback(() => show(api.guests()), [show])
  useEffect(() => {
    const again = () => { load().catch(() => setError('Could not load your guests. Reload this page to try again.')) }
    again()
    // A guest may have answered while this page was in the background.
    const back = () => { if (document.visibilityState === 'visible') again() }
    document.addEventListener('visibilitychange', back)
    return () => document.removeEventListener('visibilitychange', back)
  }, [load])

  async function add() {
    if (!newName.trim()) return
    setBusy(true); setError('')
    try {
      await api.addGuest({ name: newName.trim(), likes: [], dislikes: [], dietaryRestrictions: [] })
      setNewName('')
      await load()
    } catch { setError('Could not add that guest. Please try again.') } finally { setBusy(false) }
  }

  return (
    <Page title="Guests" subtitle="People you have over for dinner">
      <Link to="/settings" className="tap inline-flex items-center gap-1 text-tint"><Icon name="left" className="size-4" />Household</Link>
      <p className="px-1 text-subhead text-secondary">
        Say which evenings each guest comes. Those dinners are planned for everyone at the table and to what your guests
        eat, and the grocery list buys enough. Send a guest their link, and they tell you what they eat themselves.
      </p>
      {error && <p role="alert" className="px-1 text-subhead text-red">{error}</p>}
      {guests?.length === 0 && <Note>No guests yet. Add the first one below.</Note>}
      {guests?.map((g) => <GuestCard key={g.id} guest={g} onChange={load} />)}
      <form onSubmit={(e) => { e.preventDefault(); add() }} className="card flex gap-2 p-4">
        <input value={newName} onChange={(e) => setNewName(e.target.value)} placeholder="Add a guest" aria-label="New guest’s name" maxLength={80} className="field min-w-0 flex-1 rounded-full" />
        <button type="submit" disabled={busy || !newName.trim()} className="btn bg-tint-fill text-white">Add</button>
      </form>
    </Page>
  )
}

function status(g: Guest) {
  return g.ownProfile ? 'Brings their own profile'
    : g.connected ? 'Connected their account'
    : g.invitedUntil ? `Their link works until ${day(g.invitedUntil)}`
    : 'No link yet'
}

function GuestCard({ guest, onChange }: { guest: Guest; onChange: () => Promise<void> }) {
  // What the server has. Once that changes, because of a save here or by the guest, what was being typed makes way for it.
  const stored = JSON.stringify([guest.likes, guest.dislikes, guest.dietaryRestrictions, guest.isOfDrinkingAge, guest.drinkNotes])
  const [typed, setTyped] = useState<{ over: string; likes: string; dislikes: string; restr: string; ofAge: boolean; drinkNotes: string } | null>(null)
  const form = typed?.over === stored ? typed : {
    over: stored, likes: csv(guest.likes), dislikes: csv(guest.dislikes), restr: csv(guest.dietaryRestrictions),
    ofAge: guest.isOfDrinkingAge, drinkNotes: guest.drinkNotes,
  }
  const type = (field: 'likes' | 'dislikes' | 'restr' | 'drinkNotes') => (value: string) => setTyped({ ...form, [field]: value })

  const [evening, setEvening] = useState('')
  const [link, setLink] = useState<InvitationLink | null>(null) // only known right after making it: the server keeps no copy
  const [saved, setSaved] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')

  async function run(action: () => Promise<unknown>) {
    setBusy(true); setError('')
    try { await action(); await onChange() } catch { setError('That didn’t work. Please try again.') } finally { setBusy(false) }
  }
  const save = () => run(async () => {
    await api.updateGuest(guest.id, {
      name: guest.name, likes: parseCsv(form.likes), dislikes: parseCsv(form.dislikes), dietaryRestrictions: parseCsv(form.restr),
      isOfDrinkingAge: form.ofAge, drinkNotes: form.drinkNotes,
    })
    setSaved(true)
    setTimeout(() => setSaved(false), 1500)
  })
  const remove = () => {
    if (confirm(`Remove ${guest.name}? Their evenings are taken off, and their link stops working.`)) run(() => api.deleteGuest(guest.id))
  }
  const addEvening = () => { if (evening) run(async () => { await api.addGuestDinner(guest.id, evening); setEvening('') }) }
  const makeLink = () => run(async () => setLink(await api.makeGuestLink(guest.id)))
  const replaceLink = () => { if (confirm(`Make a new link for ${guest.name}? The earlier one stops working right away.`)) makeLink() }
  const cancelLink = () => run(async () => { await api.cancelGuestLink(guest.id); setLink(null) })

  const row = 'block min-h-12 w-full px-4 text-left disabled:opacity-40'
  return (
    <div className="card divide-y divide-line overflow-hidden">
      <div className="flex items-center gap-3 px-4 py-3">
        <Avatar initials={guest.name.slice(0, 1).toUpperCase()} />
        <div className="min-w-0 flex-1">
          <h2 className="font-semibold break-words">{guest.name}</h2>
          <p className="text-footnote text-secondary">{status(guest)}</p>
        </div>
        <button type="button" onClick={remove} disabled={busy} aria-label={`Remove ${guest.name}`} className="tap text-subhead text-red">Remove</button>
      </div>
      {error && <p role="alert" className="px-4 py-3 text-subhead text-red">{error}</p>}

      <div className="space-y-2 px-4 py-3">
        <div className="text-footnote font-semibold text-secondary">Coming for Dinner</div>
        <div className="flex flex-wrap items-center gap-2">
          {guest.dinners.length === 0 && <span className="text-subhead text-secondary">No evening yet</span>}
          {guest.dinners.map((d) => (
            <span key={d} className="inline-flex items-center rounded-full bg-fill pl-4 text-subhead">
              {dayLabel(d)}
              <button type="button" onClick={() => run(() => api.removeGuestDinner(guest.id, d))} aria-label={`Remove ${dayLabel(d)} for ${guest.name}`} className="icon-btn text-secondary"><Icon name="x" className="size-4" /></button>
            </span>
          ))}
        </div>
        <div className="flex flex-wrap gap-2">
          <input type="date" aria-label={`Evening ${guest.name} comes for dinner`} value={evening} onChange={(e) => setEvening(e.target.value)} className="field w-auto rounded-full" />
          <button type="button" onClick={addEvening} disabled={busy || !evening} className="btn px-3 text-tint">Add Evening</button>
        </div>
      </div>

      {guest.ownProfile ? (
        <div className="space-y-2 px-4 py-3">
          <div className="text-footnote font-semibold text-secondary">From Their Own Account</div>
          <PreferencesSummary of={guest.ownProfile} />
          <p className="text-footnote text-secondary">
            {guest.name} connected their own Palm &amp; Pine account. Dinners and drinks follow what they keep about themselves at home, as it is on the day you plan.
          </p>
        </div>
      ) : (
        <>
          {guest.connected && (
            <p className="px-4 py-3 text-footnote text-secondary">
              {guest.name} connected an account that says nothing about what they eat yet, so what is typed here counts.
            </p>
          )}
          <WordsField label="Likes" value={form.likes} onChange={type('likes')} />
          <WordsField label="Dislikes" value={form.dislikes} onChange={type('dislikes')} />
          <WordsField label="Dietary Restrictions" value={form.restr} onChange={type('restr')} />
          <DrinkFields who={guest.name} ofAge={form.ofAge} onOfAge={(ofAge) => setTyped({ ...form, ofAge })} notes={form.drinkNotes} onNotes={type('drinkNotes')} />
          <button type="button" onClick={save} disabled={busy} className={`${row} font-medium text-tint`}>
            {saved ? `Saved ${guest.name}` : `Save ${guest.name}`}
          </button>
        </>
      )}

      {!guest.invitedUntil && <button type="button" onClick={makeLink} disabled={busy} className={`${row} text-tint`}>Invite with a Link</button>}
      {guest.invitedUntil && link && (
        <div className="space-y-2 px-4 py-3">
          <p className="text-subhead text-secondary">
            Send this link to {guest.name} only. It shows them the evenings they are invited and lets them say what they eat,
            without an account. It works for 30 days, and is shown only now.
          </p>
          <LinkActions url={`${shareableOrigin(link.lanHost)}/guest#${link.token}`} title="You’re invited to dinner" openLabel={null} />
        </div>
      )}
      {guest.invitedUntil && !link && <button type="button" onClick={replaceLink} disabled={busy} className={`${row} text-tint`}>Make a New Link</button>}
      {guest.invitedUntil && <button type="button" onClick={cancelLink} disabled={busy} className={`${row} text-red`}>Cancel Link</button>}
    </div>
  )
}
