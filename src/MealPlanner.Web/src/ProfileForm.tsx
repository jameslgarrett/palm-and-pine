import { useEffect, useRef, useState, type ReactNode } from 'react'
import type { Drinks, PersonProfile, Preferences } from './api'
import { Avatar } from './pages/ProfileMenu'
import { DrinkFields, WordsField } from './preferences'
import { Spinner } from './Spinner'
import { Group } from './ui'
import { csv, parseCsv } from './words'

/**
 * A person's photo, name, and what they eat and drink. It is Your Profile, and a master admin changes somebody else's with it.
 * `load` and `save` say whose. They must stay the same ones while the form is open.
 */
export function ProfileForm({ own, photo, onPhoto, load, save, emailNote, emailLocked }: {
  own: boolean   // the words say "you"
  photo?: string; onPhoto: (file: File | null) => Promise<void>
  load: () => Promise<PersonProfile>; save: (p: PersonProfile) => Promise<PersonProfile>
  emailNote?: string; emailLocked?: boolean   // the email is what they sign in with, so not everybody who sees it can change it
}) {
  const [firstName, setFirstName] = useState('')
  const [lastName, setLastName] = useState('')
  const [email, setEmail] = useState('')
  const [drinks, setDrinks] = useState<Drinks | null>(null) // on their card under Family Members. Null: no household, so no card
  const [food, setFood] = useState<Typed | null>(null)      // the same card's three lists, as text with commas
  const [loaded, setLoaded] = useState(false) // what is typed or saved before that would be lost
  const [saving, setSaving] = useState(false)
  const [msg, setMsg] = useState('')
  const [err, setErr] = useState('')

  useEffect(() => {
    let left = false   // an answer that comes late must not undo what somebody changed meanwhile
    load().then((p) => {
      if (left) return
      setFirstName(p.firstName ?? ''); setLastName(p.lastName ?? ''); setEmail(p.email ?? '')
      setDrinks(p.drinks); setFood(typed(p.food))
      setLoaded(true)
    }).catch(() => { if (!left) setErr(`Could not load ${own ? 'your' : 'this'} profile. Reload this page to try again.`) })
    return () => { left = true }
  }, [load, own])

  async function submit() {
    setSaving(true); setMsg(''); setErr('')
    try {
      const saved = await save({ firstName: firstName.trim(), lastName: lastName.trim(), email: email.trim(), drinks,
        food: food && { likes: parseCsv(food.likes), dislikes: parseCsv(food.dislikes), dietaryRestrictions: parseCsv(food.dietaryRestrictions) } })
      setDrinks(saved.drinks); setFood(typed(saved.food)) // as it was saved: tidied, and no longer than fits
      setMsg('Saved'); setTimeout(() => setMsg(''), 2500)
    } catch {
      setErr(emailLocked ? 'Could not save. Please try again.' : 'Could not save — the email may already be in use.')
    } finally { setSaving(false) }
  }

  const initials = ((firstName[0] ?? '') + (lastName[0] ?? '') || (email || '?').slice(0, 2)).toUpperCase()
  return (
    <>
      <PhotoField own={own} photo={photo} initials={initials} onChange={onPhoto} />

      <Group footer={emailNote}>
        <Row label="First Name"><input value={firstName} onChange={(e) => setFirstName(e.target.value)} disabled={!loaded} autoComplete={own ? 'given-name' : 'off'} className="min-h-12 min-w-0 flex-1 bg-transparent" /></Row>
        <Row label="Last Name"><input value={lastName} onChange={(e) => setLastName(e.target.value)} disabled={!loaded} autoComplete={own ? 'family-name' : 'off'} className="min-h-12 min-w-0 flex-1 bg-transparent" /></Row>
        <Row label="Email"><input type="email" value={email} onChange={(e) => setEmail(e.target.value)} autoComplete={own ? 'email' : 'off'} disabled={!loaded || emailLocked} className="min-h-12 min-w-0 flex-1 bg-transparent disabled:text-secondary" /></Row>
      </Group>

      {food && (
        <Group title={own ? 'What You Eat' : 'What They Eat'} footer={`The week is planned around these on the days ${own ? 'you’re' : 'they’re'} home.`}>
          <WordsField label="Likes" value={food.likes} onChange={(likes) => setFood({ ...food, likes })} />
          <WordsField label="Dislikes" value={food.dislikes} onChange={(dislikes) => setFood({ ...food, dislikes })} />
          <WordsField label="Dietary Restrictions" value={food.dietaryRestrictions} onChange={(dietaryRestrictions) => setFood({ ...food, dietaryRestrictions })} />
        </Group>
      )}

      {drinks && (
        <Group title={own ? 'What You Drink' : 'What They Drink'} footer={`What ${own ? 'you eat and drink is the same as on your' : 'they eat and drink is the same as on their'} card under Family Members, where everyone in the household sees it.`}>
          <DrinkFields who={own ? 'you' : 'them'} ofAge={drinks.isOfDrinkingAge} onOfAge={(isOfDrinkingAge) => setDrinks({ ...drinks, isOfDrinkingAge })}
            notes={drinks.drinkNotes} onNotes={(drinkNotes) => setDrinks({ ...drinks, drinkNotes })} />
        </Group>
      )}

      <div className="space-y-2">
        <button type="button" onClick={submit} disabled={saving || !loaded} className="btn min-h-13 w-full bg-tint-fill text-white">{saving && <Spinner />}{saving ? 'Saving…' : 'Save Profile'}</button>
        <p role="status" className="text-center text-subhead text-green">{msg}</p>
        {err && <p role="alert" className="text-center text-subhead text-red">{err}</p>}
      </div>
    </>
  )
}

/** Tap to choose a photo, or drop one here. It is saved right away. */
function PhotoField({ own, photo, initials, onChange }: { own: boolean; photo?: string; initials: string; onChange: (file: File | null) => Promise<void> }) {
  const fileRef = useRef<HTMLInputElement>(null)
  const [dragging, setDragging] = useState(false)
  const [busy, setBusy] = useState('')
  const [problem, setProblem] = useState('')

  async function change(file?: File | null) {
    if (file === undefined || busy) return
    setBusy(file ? 'Uploading…' : 'Removing…'); setProblem('')
    try { await onChange(file) }
    catch { setProblem(file ? 'This photo could not be saved. Try again, or try another one.' : 'The photo was not removed. Please try again.') }
    finally { setBusy('') }
  }
  const remove = () => { if (confirm(`Remove ${own ? 'your' : 'this person’s'} photo? ${own ? 'Your' : 'Their'} initials show instead.`)) change(null) }

  return (
    <div className="space-y-1 text-center">
      <button type="button" onClick={() => fileRef.current?.click()}
        onDragOver={(e) => { e.preventDefault(); setDragging(true) }}
        onDragLeave={() => setDragging(false)}
        onDrop={(e) => { e.preventDefault(); setDragging(false); change(e.dataTransfer.files?.[0]) }}
        className={`mx-auto flex flex-col items-center gap-2 rounded-3xl p-4 ${dragging ? 'bg-fill' : ''}`}>
        <Avatar photo={photo} initials={initials} className="size-24 text-[2rem]" />
        <span className="inline-flex items-center gap-2 font-medium text-tint">{busy ? <><Spinner /> {busy}</> : 'Choose or Drop a Photo'}</span>
      </button>
      {photo && <button type="button" onClick={remove} disabled={!!busy} className="tap text-subhead text-red">Remove Photo</button>}
      {problem && <p role="alert" className="text-subhead text-red">{problem}</p>}
      <input ref={fileRef} type="file" accept="image/*" aria-label="Photo file" className="hidden"
        onChange={(e) => { change(e.target.files?.[0]); e.target.value = '' }} />   {/* so the same file can be chosen again */}
    </div>
  )
}

type Typed = { likes: string; dislikes: string; dietaryRestrictions: string }

/** Three lists as the text somebody edits. */
const typed = (food: Preferences | null): Typed | null =>
  food && { likes: csv(food.likes), dislikes: csv(food.dislikes), dietaryRestrictions: csv(food.dietaryRestrictions) }

function Row({ label, children }: { label: string; children: ReactNode }) {
  return <label className="flex items-center gap-3 px-4"><span className="w-24 shrink-0">{label}</span>{children}</label>
}
