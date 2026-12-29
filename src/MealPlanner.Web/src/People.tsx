import { useEffect, useState } from 'react'
import { Link } from 'react-router'
import { api, type ListedAccount } from './api'
import { Icon } from './Icon'
import { Avatar } from './pages/ProfileMenu'
import { shownPhoto } from './photoFile'
import { Group, Problem } from './ui'
import { useAnswer } from './useAnswer'

const nameOf = (a: ListedAccount) => [a.firstName, a.lastName].filter(Boolean).join(' ')
const initialsOf = (a: ListedAccount) => ((a.firstName?.[0] ?? '') + (a.lastName?.[0] ?? '') || a.email.slice(0, 2)).toUpperCase()

/** Everybody who can sign in, for the master admin: also those in no household, whom the list of households doesn't have. */
export function People() {
  const [accounts, show] = useAnswer<ListedAccount[] | null>(null)
  const [error, setError] = useState('')
  useEffect(() => { show(api.accounts()).catch(() => setError('Could not load the people. Reload this page to try again.')) }, [show])

  return (
    <Group title="People" footer="Everybody who can sign in. Open somebody to change their photo, their name, and what they eat and drink.">
      {!accounts && !error && <p className="px-4 py-3 text-subhead text-secondary">Loading…</p>}
      {accounts?.map((a) => (
        <Link key={a.id} to={`/admin/people/${a.id}`} className="flex min-h-13 items-center gap-3 px-4 py-2">
          <Avatar photo={shownPhoto(a.photo)} initials={initialsOf(a)} />
          <span className="min-w-0 flex-1">
            <span className="block font-medium break-words">{nameOf(a) || a.email}</span>
            {nameOf(a) && <span className="block text-footnote break-words text-secondary">{a.email}</span>}
            <span className="block text-footnote break-words text-secondary">{a.households.map((h) => h.name).join(', ') || 'In no household'}</span>
          </span>
          {a.isMasterAdmin && <span className="shrink-0 rounded-full bg-fill px-3 py-1 text-footnote font-medium">Master Admin</span>}
          <Icon name="right" className="size-4 shrink-0 text-secondary" />
        </Link>
      ))}
      <Problem className="px-4 py-3">{error}</Problem>
    </Group>
  )
}
