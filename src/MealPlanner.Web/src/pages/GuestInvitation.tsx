import { useEffect, useRef, useState } from 'react'
import { api, HttpError, type GuestInvitation as Invitation } from '../api'
import { useAuth } from '../auth'
import { dayLabel } from '../dates'
import { DrinkFields, PreferencesSummary, WordsField } from '../preferences'
import { csv, parseCsv } from '../words'
import { Screen, Strong } from './Join'
import { SignInForm } from './Login'

/**
 * Where a dinner guest's link leads: the evenings they are invited, and what they eat. It needs no account. A guest who
 * has one can sign in and bring the preferences they keep in their own household.
 */
export default function GuestInvitation() {
  const { authed, email, signOut } = useAuth()
  // The secret comes after the #, which browsers send to no server, so it is in no log.
  const token = window.location.hash.slice(1)
  const [invitation, setInvitation] = useState<Invitation | null>(null)
  const [form, setForm] = useState({ likes: '', dislikes: '', restr: '', ofAge: false, drinkNotes: '' })
  const filled = useRef(false) // signing in opens the invitation again, which must not undo what was being typed
  const [problem, setProblem] = useState('')
  const [busy, setBusy] = useState(false)
  const [msg, setMsg] = useState('')
  const [error, setError] = useState('')

  function show(i: Invitation, typed = false) {
    setInvitation(i)
    if (!typed) setForm({ likes: csv(i.likes), dislikes: csv(i.dislikes), restr: csv(i.dietaryRestrictions), ofAge: i.isOfDrinkingAge, drinkNotes: i.drinkNotes })
  }

  useEffect(() => {
    let current = true
    api.openGuestLink(token).then((i) => { if (current) { show(i, filled.current); filled.current = true } }).catch((e) => {
      if (current) setProblem(e instanceof HttpError && e.status === 404
        ? 'This link no longer works. It may have been cancelled or replaced, or it is more than 30 days old. Ask your hosts for a new one.'
        : 'Could not reach the server. Make sure the app is running and reload this page.')
    })
    return () => { current = false }
  }, [authed, token]) // who is signed in decides whether the connected account is theirs

  async function run(action: () => Promise<Invitation>, done: string, refused = 'That didn’t work. Please try again.') {
    setBusy(true); setMsg(''); setError('')
    try { show(await action()); setMsg(done) }
    catch (e) { setError(e instanceof HttpError && e.status === 409 ? refused : 'That didn’t work. Please try again.') }
    finally { setBusy(false) }
  }
  const save = () => run(() => api.saveGuestPreferences(token, {
    likes: parseCsv(form.likes), dislikes: parseCsv(form.dislikes), dietaryRestrictions: parseCsv(form.restr),
    isOfDrinkingAge: form.ofAge, drinkNotes: form.drinkNotes,
  }), 'Saved. Thank you!')
  const connect = () => run(() => api.connectGuestAccount(token), 'Your own profile is used from now on.',
    'This account lives in this household, so it is no guest there. Use another account, or type what you eat above.')
  const disconnect = () => run(() => api.disconnectGuestAccount(token), 'Your own profile is no longer used.')

  if (problem) return <Screen title="Can’t Open This"><p role="alert" className="text-center text-secondary">{problem}</p></Screen>
  if (!invitation) return <Screen title="You’re Invited to Dinner"><p className="text-center text-secondary">Loading…</p></Screen>

  const { household, name, dinners, ownProfile, connected, connectedToYou } = invitation
  return (
    <Screen title="You’re Invited to Dinner">
      <p className="text-center text-secondary">Hello <Strong>{name}</Strong>. <Strong>{household}</Strong> is having you over.</p>

      <section className="space-y-2">
        <h2 className="px-4 text-subhead font-semibold text-secondary">When</h2>
        <ul className="card divide-y divide-line overflow-hidden">
          {dinners.map((d) => <li key={d} className="px-4 py-3">{dayLabel(d)}</li>)}
          {dinners.length === 0 && <li className="px-4 py-3 text-secondary">No evening is set yet.</li>}
        </ul>
      </section>

      {ownProfile ? (
        <section className="space-y-2">
          <h2 className="px-4 text-subhead font-semibold text-secondary">{connectedToYou ? 'From Your Own Profile' : 'From a Connected Account'}</h2>
          <div className="card space-y-2 p-4">
            <PreferencesSummary of={ownProfile} />
            <p className="text-footnote text-secondary">
              {connectedToYou
                ? 'This is what you keep about yourself in your own household. Change it there, and dinner here follows. You can stop this at any time, here or in your profile.'
                : 'A Palm & Pine account is connected to this invitation, and dinner follows what it says.'}
            </p>
          </div>
        </section>
      ) : (
        <form onSubmit={(e) => { e.preventDefault(); save() }} className="space-y-2">
          <h2 className="px-4 text-subhead font-semibold text-secondary">What You Eat</h2>
          <div className="card divide-y divide-line overflow-hidden">
            <WordsField label="Likes" value={form.likes} onChange={(likes) => setForm({ ...form, likes })} placeholder="Salmon, anything spicy" />
            <WordsField label="Dislikes" value={form.dislikes} onChange={(dislikes) => setForm({ ...form, dislikes })} placeholder="Mushrooms, olives" />
            <WordsField label="Dietary Restrictions" value={form.restr} onChange={(restr) => setForm({ ...form, restr })} placeholder="Vegetarian, no nuts" />
          </div>
          <p className="px-4 text-footnote text-secondary">Separate with commas. Your hosts see this, and dinner is planned around it.</p>
          <h2 className="px-4 pt-3 text-subhead font-semibold text-secondary">What You Drink</h2>
          <div className="card divide-y divide-line overflow-hidden">
            <DrinkFields who="you" ofAge={form.ofAge} onOfAge={(ofAge) => setForm({ ...form, ofAge })} notes={form.drinkNotes} onNotes={(drinkNotes) => setForm({ ...form, drinkNotes })} />
          </div>
          <p className="px-4 text-footnote text-secondary">Your hosts use this when they choose a drink to go with dinner.</p>
          <button type="submit" disabled={busy} className="btn min-h-13 w-full bg-tint-fill text-white">{busy ? 'Saving…' : 'Save'}</button>
        </form>
      )}

      <p role="status" className="text-center text-subhead text-green">{msg}</p>
      {error && <p role="alert" className="text-center text-subhead text-red">{error}</p>}

      {connectedToYou ? (
        <div className="space-y-2">
          {!ownProfile && <p className="px-4 text-footnote text-secondary">Your account is connected, but it says nothing about what you eat or drink yet. Until it does, what you type here counts.</p>}
          <button type="button" onClick={disconnect} disabled={busy} className="btn min-h-13 w-full bg-fill">Stop Using My Profile</button>
        </div>
      ) : authed ? (
        <div className="space-y-2">
          <p className="px-4 text-footnote text-secondary">
            You are signed in to Palm &amp; Pine as <Strong>{email}</Strong>.
            {connected ? ' Another account is connected to this invitation.' : ' Your hosts can cook to what you keep about yourself in your own household, also after you change it there.'}
          </p>
          <button type="button" onClick={connect} disabled={busy} className="btn min-h-13 w-full bg-fill">Use My Own Profile</button>
          <button type="button" onClick={signOut} disabled={busy} className="btn min-h-13 w-full text-tint">Use Another Account</button>
        </div>
      ) : (
        <details className="space-y-3">
          <summary className="btn min-h-13 w-full cursor-pointer list-none bg-fill [&::-webkit-details-marker]:hidden">I Have a Palm &amp; Pine Account</summary>
          <p className="px-4 text-footnote text-secondary">Sign in, and your hosts can cook to what you already keep about yourself in your own household.</p>
          <SignInForm />
        </details>
      )}
    </Screen>
  )
}
