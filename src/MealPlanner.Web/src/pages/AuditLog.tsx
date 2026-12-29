import { useEffect, useRef, useState } from 'react'
import { api, type LogChange, type LogEntry } from '../api'
import { MasterAdminPage } from '../MasterAdminPage'
import { Note, Problem, SearchField } from '../ui'

/** What master admins did in Master Admin and as somebody else. It can only be read. */
export default function AuditLog() {
  return <MasterAdminPage title="Log" subtitle="What master admins did, and who it really was. Nobody can change or delete it here."><Entries /></MasterAdminPage>
}

function Entries() {
  const [about, setAbout] = useState('')
  const [entries, setEntries] = useState<LogEntry[] | null>(null)
  const [hasMore, setHasMore] = useState(false)
  const [error, setError] = useState('')
  const [tries, setTries] = useState(0)
  const asked = useRef('')   // what the entries on screen are about, so that a late page of another search is left out

  useEffect(() => {
    asked.current = about
    const timer = setTimeout(() => {
      api.log(about).then((page) => { if (asked.current === about) { setEntries(page.entries); setHasMore(page.hasMore); setError('') } })
        .catch(() => { if (asked.current === about) setError('Could not load the log.') })
    }, about ? 300 : 0)   // not for every letter
    return () => clearTimeout(timer)
  }, [about, tries])

  async function older() {
    setError('')
    try {
      const page = await api.log(about, entries!.at(-1)!.id)
      if (asked.current === about) { setEntries([...entries!, ...page.entries]); setHasMore(page.hasMore) }
    } catch { setError('Could not load the older ones.') }
  }

  return (
    <>
      <SearchField label="Person, household or change" value={about} onChange={setAbout} />
      {error && <div className="space-y-2 px-4"><Problem>{error}</Problem><button type="button" onClick={() => setTries((n) => n + 1)} className="btn bg-fill text-tint">Try Again</button></div>}
      {!entries && !error && <Note>Loading…</Note>}
      {entries?.length === 0 && <Note>{about ? 'Nothing in the log is about this.' : 'Nothing yet.'}</Note>}
      {!!entries?.length && <ul aria-label="Entries, the newest first" className="space-y-3">{entries.map((e) => <Entry key={e.id} entry={e} />)}</ul>}
      {hasMore && <button type="button" onClick={older} className="btn w-full bg-fill text-tint">Show Older</button>}
    </>
  )
}

const when = (time: string) => new Date(time).toLocaleString(undefined, { weekday: 'short', month: 'short', day: 'numeric', year: 'numeric', hour: 'numeric', minute: '2-digit', second: '2-digit' })
const clock = (time: string) => new Date(time).toLocaleTimeString(undefined, { hour: 'numeric', minute: '2-digit' })

function Entry({ entry: e }: { entry: LogEntry }) {
  const isRequest = /^[A-Z]+ \//.test(e.what)
  const total = e.changes.length + e.moreChanges
  const title = !isRequest ? e.what : e.changes.length ? `${inWords(e.changes[0])}${total > 1 ? `, and ${total - 1} more` : ''}` : 'Nothing was changed'
  return (
    <li className="card space-y-2 px-4 py-3">
      <div>
        <p className="text-footnote text-secondary"><time dateTime={e.at}>{when(e.at)}</time></p>
        <h2 className="font-semibold break-words">{title}</h2>
        {e.refused && <p className="text-subhead font-medium text-red">Refused</p>}
      </div>
      <dl className="grid grid-cols-[auto_minmax(0,1fr)] gap-x-3 gap-y-0.5 text-subhead">
        <Line name="By">{e.actor ?? 'Somebody with a link, without a sign-in'}</Line>
        {e.account && <Line name={e.sessionId ? 'As' : 'Account'}>{e.account}</Line>}
        {e.household && <Line name="Household">{e.household}</Line>}
        {e.sessionEndsAt && <Line name="Until">{clock(e.sessionEndsAt)} at the latest</Line>}
        {isRequest && <Line name="Request">{e.what}</Line>}
        {e.fromBackup && <Line name="Source">Added by restoring the backup of {when(e.fromBackup)}</Line>}
      </dl>
      {total > 0 && (
        <details>
          <summary className="tap text-subhead text-tint">{total === 1 ? 'Show What Changed' : `Show ${total} Changes`}</summary>
          <ul className="divide-y divide-line">{e.changes.map((c) => <Change key={c.id} change={c} />)}</ul>
          {e.moreChanges > 0 && <p className="pt-2 text-footnote text-secondary">And {e.moreChanges} more, which this page doesn’t show.</p>}
        </details>
      )}
    </li>
  )
}

function Line({ name, children }: { name: string; children: React.ReactNode }) {
  return <><dt className="text-secondary">{name}</dt><dd className="break-words">{children}</dd></>
}

function Change({ change: c }: { change: LogChange }) {
  const columns = [...new Set([...Object.keys(c.before ?? {}), ...Object.keys(c.after ?? {})])]
  return (
    <li className="space-y-1 py-2 text-subhead">
      <h3 className="font-medium break-words">{inWords(c)}</h3>
      <dl className="grid grid-cols-[minmax(0,2fr)_minmax(0,5fr)] gap-x-3 gap-y-0.5 text-footnote">
        {columns.map((name) => (
          <Line key={name} name={words(name)}>
            {!c.before ? shown(c.after?.[name]) : !c.after ? shown(c.before[name]) : <>{shown(c.before[name])} <span aria-label="became">→</span> {shown(c.after[name])}</>}
          </Line>
        ))}
      </dl>
    </li>
  )
}

/** "MealPlanEntries" is called "meal plan entries" here. */
const words = (name: string) => name.replace(/([a-z])([A-Z])/g, '$1 $2').toLowerCase()
const ONE: Record<string, string> = { AspNetUsers: 'account', ApplianceCatalog: 'appliance', MealPlans: 'week', MealPlanEntries: 'meal', Profiles: 'household settings',
  Staples: 'regular item', NeededItems: 'last-minute item', ShoppingLists: 'grocery list', ShoppingListLines: 'grocery item' }
const one = (table: string) => ONE[table] ?? words(table).replace(/ies$/, 'y').replace(/s$/, '')

/** "Added member “Robin”" */
const inWords = (c: LogChange) => `${!c.before ? 'Added' : !c.after ? 'Deleted' : 'Changed'} ${one(c.table)}${c.name ? ` “${c.name}”` : ''}`

function shown(value: unknown): string {
  if (value === null || value === undefined || value === '' || (Array.isArray(value) && !value.length)) return 'nothing'
  if (typeof value === 'boolean') return value ? 'yes' : 'no'
  if (typeof value === 'string' && /^[0-9a-f]{8}-[0-9a-f-]{27}$/.test(value)) return value.slice(0, 8)   // another row
  if (Array.isArray(value)) return value.map(shown).join(', ')
  return typeof value === 'object' ? JSON.stringify(value) : String(value)
}
