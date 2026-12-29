import { useCallback, useEffect, useMemo, useState } from 'react'
import { useParams, useSearchParams } from 'react-router'
import { api, HttpError, type Account, type PersonProfile } from '../api'
import { MasterAdminPage } from '../MasterAdminPage'
import { profilePhoto, shownPhoto } from '../photoFile'
import { ProfileForm } from '../ProfileForm'
import ReminderSettings from '../ReminderSettings'
import { Group, Note, PopUp, Problem } from '../ui'
import { useAuth } from '../useAuth'

/** Somebody's profile, for the master admin. It is the same form as Your Profile, and the log says what was changed. */
export default function PersonAdmin() {
  const { id } = useParams()
  return <MasterAdminPage title="Edit Profile"><Loaded key={id} id={id!} /></MasterAdminPage>
}

type Person = Account & { profile: PersonProfile }

function Loaded({ id }: { id: string }) {
  const [person, setPerson] = useState<Person | null>(null)
  const [problem, setProblem] = useState('')
  useEffect(() => {
    api.account(id).then(setPerson, (e) => setProblem(e instanceof HttpError && e.status === 404 ? 'There is no such person.' : 'Could not load this person. Reload this page to try again.'))
  }, [id])

  if (problem) return <Problem className="px-4">{problem}</Problem>
  if (!person) return <Note>Loading…</Note>
  return <Person person={person} onChange={(part) => setPerson((now) => now && { ...now, ...part })} />
}

function Person({ person, onChange }: { person: Person; onChange: (part: Partial<Person>) => void }) {
  const auth = useAuth()
  const [params, setParams] = useSearchParams()
  const { id, households } = person
  const household = households.find((h) => h.id === params.get('household')) ?? households[0]   // none: somebody in no household
  const { firstName, lastName, email } = person.profile
  const isMe = email === auth.email   // then the picture at the top of this page is theirs too

  const load = useCallback(() => api.account(id, household?.id).then((p) => p.profile), [id, household?.id])
  const reminders = useMemo(() => household && {
    load: () => api.accountReminders(id, household.id), save: (r: Parameters<typeof api.saveReminders>[0]) => api.saveAccountReminders(id, household.id, r),
  }, [id, household])

  async function save(p: PersonProfile) {
    const profile = await api.updateAccount(id, household?.id, p)
    onChange({ profile })
    if (isMe) await auth.refresh()
    return profile
  }
  async function savePhoto(file: File | null) {
    const photo = file && await profilePhoto(file)
    await api.saveAccountPhoto(id, photo)
    onChange({ photo })
    if (isMe) await auth.refresh()
  }

  return (
    <>
      <div className="px-1">
        <h2 className="text-title font-bold break-words">{[firstName, lastName].filter(Boolean).join(' ') || email}</h2>
        <p className="text-subhead text-secondary">{isMe ? 'This is you. ' : ''}{person.isMasterAdmin ? 'Master admin. ' : ''}What you change here is in the log.</p>
      </div>
      {household ? (
        <Group title="Household" footer={households.length > 1 ? 'What they eat, what they drink and their reminders are kept in each household. Save before you choose another one.' : undefined}>
          {households.length > 1 ? (
            <div className="p-4">
              <PopUp label="Household" value={household.id} onChange={(next) => setParams({ household: next }, { replace: true })}>
                {households.map((h) => <option key={h.id} value={h.id}>{h.name}</option>)}
              </PopUp>
            </div>
          ) : <p className="px-4 py-3 break-words">{household.name}</p>}
          {household.outOfUseSince && <p className="px-4 py-3 text-subhead text-secondary">Out of use, so they can’t open it now.</p>}
        </Group>
      ) : <p className="px-4 text-subhead text-secondary">In no household, so there is nothing about food, drinks or reminders to change.</p>}

      <ProfileForm key={household?.id} own={false} photo={shownPhoto(person.photo)} onPhoto={savePhoto} load={load} save={save}
        emailNote="They sign in with this email. If you change it, tell them, because the app doesn’t. Within an hour they have to sign in again with the new one." />

      {reminders && <ReminderSettings key={`reminders-${household.id}`} of={reminders} />}
      <p className="px-4 text-footnote text-secondary">
        Their password, notifications and where they are a dinner guest are only for them. If they forgot their password, make a link under Master Admin.
      </p>
    </>
  )
}
