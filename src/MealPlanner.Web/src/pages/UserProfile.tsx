import { useEffect, useRef, useState, type ReactNode } from 'react'
import { useAuth } from '../useAuth'
import { api, type Drinks, type Preferences } from '../api'
import { DrinkFields, WordsField } from '../preferences'
import { csv, parseCsv } from '../words'
import { Spinner } from '../Spinner'
import { Group, Page } from '../ui'
import NotificationSettings from '../NotificationSettings'
import ReminderSettings from '../ReminderSettings'
import GuestOf from '../GuestOf'
import { UsageStatistics } from '../UsageStatistics'
import { SignOutButton } from '../SignOutButton'
import { somebodyElse, theirName } from '../signedInAs'
import ChangePassword from './ChangePassword'
import { Avatar } from './ProfileMenu'

export default function UserProfile() {
  const auth = useAuth()
  const fileRef = useRef<HTMLInputElement>(null)
  const [dragging, setDragging] = useState(false)
  const [uploading, setUploading] = useState(false)
  const [photoProblem, setPhotoProblem] = useState('')

  const [firstName, setFirstName] = useState('')
  const [lastName, setLastName] = useState('')
  const [email, setEmail] = useState('')
  const [drinks, setDrinks] = useState<Drinks | null>(null) // on their card under Family Members. Null: no household, so no card
  const [food, setFood] = useState<Typed | null>(null)      // the same card's three lists, as text with commas
  const [loaded, setLoaded] = useState(false) // saving before that would erase the name
  const [saving, setSaving] = useState(false)
  const [msg, setMsg] = useState('')
  const [err, setErr] = useState('')

  useEffect(() => {
    let left = false   // an answer that comes late must not undo what somebody changed meanwhile
    api.me().then((m) => {
      if (left) return
      setFirstName(m.firstName ?? ''); setLastName(m.lastName ?? ''); setEmail(m.email ?? '')
      setDrinks(m.drinks); setFood(typed(m.food))
      setLoaded(true)
    }).catch(() => { if (!left) setErr('Could not load your profile. Reload this page to try again.') })
    return () => { left = true }
  }, [])

  const initials = ((firstName[0] ?? '') + (lastName[0] ?? '') || (auth.email ?? '?').slice(0, 2)).toUpperCase()

  async function onFile(file?: File) {
    if (!file || uploading) return
    setUploading(true); setPhotoProblem('')
    try { await auth.uploadPhoto(file) } catch { setPhotoProblem('This photo could not be saved. Try again, or try another one.') } finally { setUploading(false) }
  }

  async function save() {
    setSaving(true); setMsg(''); setErr('')
    try {
      const saved = await api.updateMe(firstName.trim(), lastName.trim(), email.trim(), drinks,
        food && { likes: parseCsv(food.likes), dislikes: parseCsv(food.dislikes), dietaryRestrictions: parseCsv(food.dietaryRestrictions) })
      setDrinks(saved.drinks); setFood(typed(saved.food)) // as it was saved: tidied, and no longer than fits
      await auth.refresh()
      setMsg('Saved'); setTimeout(() => setMsg(''), 2500)
    } catch {
      setErr('Could not save — the email may already be in use.')
    } finally { setSaving(false) }
  }

  return (
    <Page title="Your Profile">
      {/* Tap to choose a photo, or drop one here */}
      <button type="button" onClick={() => fileRef.current?.click()}
        onDragOver={(e) => { e.preventDefault(); setDragging(true) }}
        onDragLeave={() => setDragging(false)}
        onDrop={(e) => { e.preventDefault(); setDragging(false); onFile(e.dataTransfer.files?.[0]) }}
        className={`mx-auto flex flex-col items-center gap-2 rounded-3xl p-4 ${dragging ? 'bg-fill' : ''}`}>
        <Avatar photo={auth.photo} initials={initials} className="size-24 text-[2rem]" />
        <span className="inline-flex items-center gap-2 font-medium text-tint">{uploading ? <><Spinner /> Uploading…</> : 'Choose or Drop a Photo'}</span>
      </button>
      {photoProblem && <p role="alert" className="text-center text-subhead text-red">{photoProblem}</p>}
      <input ref={fileRef} type="file" accept="image/*" aria-label="Photo file" className="hidden"
        onChange={(e) => { onFile(e.target.files?.[0]); e.target.value = '' }} />   {/* so the same file can be chosen again */}

      <Group footer={somebodyElse && `Only ${theirName} can change the email they sign in with.`}>
        <Row label="First Name"><input value={firstName} onChange={(e) => setFirstName(e.target.value)} autoComplete="given-name" className="min-h-12 min-w-0 flex-1 bg-transparent" /></Row>
        <Row label="Last Name"><input value={lastName} onChange={(e) => setLastName(e.target.value)} autoComplete="family-name" className="min-h-12 min-w-0 flex-1 bg-transparent" /></Row>
        <Row label="Email"><input type="email" value={email} onChange={(e) => setEmail(e.target.value)} autoComplete="email" disabled={!!somebodyElse} className="min-h-12 min-w-0 flex-1 bg-transparent disabled:text-secondary" /></Row>
      </Group>

      {food && (
        <Group title="What You Eat" footer="The week is planned around these on the days you’re home.">
          <WordsField label="Likes" value={food.likes} onChange={(likes) => setFood({ ...food, likes })} />
          <WordsField label="Dislikes" value={food.dislikes} onChange={(dislikes) => setFood({ ...food, dislikes })} />
          <WordsField label="Dietary Restrictions" value={food.dietaryRestrictions} onChange={(dietaryRestrictions) => setFood({ ...food, dietaryRestrictions })} />
        </Group>
      )}

      {drinks && (
        <Group title="What You Drink" footer="What you eat and drink is the same as on your card under Family Members, where everyone in the household sees it.">
          <DrinkFields who="you" ofAge={drinks.isOfDrinkingAge} onOfAge={(isOfDrinkingAge) => setDrinks({ ...drinks, isOfDrinkingAge })}
            notes={drinks.drinkNotes} onNotes={(drinkNotes) => setDrinks({ ...drinks, drinkNotes })} />
        </Group>
      )}

      <div className="space-y-2">
        <button type="button" onClick={save} disabled={saving || !loaded} className="btn min-h-13 w-full bg-tint-fill text-white">{saving && <Spinner />}{saving ? 'Saving…' : 'Save Profile'}</button>
        <p role="status" className="text-center text-subhead text-green">{msg}</p>
        {err && <p role="alert" className="text-center text-subhead text-red">{err}</p>}
      </div>

      {somebodyElse ? (
        <>
          {drinks && <ReminderSettings />}
          <p className="px-4 text-footnote text-secondary">Their password, notifications and where their profile is used are only for {theirName}, so they aren’t shown here.</p>
        </>
      ) : (
        <>
          <GuestOf />

          <NotificationSettings />
          {drinks && <ReminderSettings />}

          <UsageStatistics />

          <ChangePassword />
        </>
      )}

      <Group><SignOutButton className="block min-h-12 w-full px-4 text-red" /></Group>
    </Page>
  )
}

type Typed = { likes: string; dislikes: string; dietaryRestrictions: string }

/** Three lists as the text somebody edits. */
const typed = (food: Preferences | null): Typed | null =>
  food && { likes: csv(food.likes), dislikes: csv(food.dislikes), dietaryRestrictions: csv(food.dietaryRestrictions) }

function Row({ label, children }: { label: string; children: ReactNode }) {
  return <label className="flex items-center gap-3 px-4"><span className="w-24 shrink-0">{label}</span>{children}</label>
}
