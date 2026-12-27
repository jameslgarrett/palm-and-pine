import { Fragment, useCallback, useEffect, useRef, useState, type ReactNode } from 'react'
import { api, HttpError, type Backblaze, type BackupSummary, type StoredBackup } from './api'
import { Icon } from './Icon'
import { signOut } from './signIn'
import { Group, Sheet } from './ui'
import { useAnswer } from './useAnswer'

const GUIDE = 'https://github.com/jameslgarrett/palm-and-pine/blob/main/docs/user-guide/backups.md#every-day-to-backblaze-b2'
const FEW = 5

type Choice = { file: File } | { stored: StoredBackup }

/** Backups of every household: one to keep yourself, and one a day in Backblaze B2. */
export function Backups() {
  const [cloud, show] = useAnswer<Backblaze | undefined>(undefined)
  const [busy, setBusy] = useState('')
  const [problem, setProblem] = useState('')
  const [choice, setChoice] = useState<Choice>()
  const [all, setAll] = useState(false)
  const picker = useRef<HTMLInputElement>(null)

  const load = useCallback(() => show(api.backblaze()), [show])
  useEffect(() => { load().catch(() => setProblem('Could not read the backups in Backblaze.')) }, [load])

  async function run(what: string, work: () => Promise<unknown>, failed: string) {
    setBusy(what); setProblem('')
    try { await work() }
    catch (e) { setProblem(`${failed} ${e instanceof Error ? e.message : ''}`) }
    finally { setBusy('') }
  }

  const stored = cloud?.backups ?? []
  const newest = stored.find((b) => b.fromHere)

  return (
    <>
      <Group title="Backup File" footer="Everything in the app, for every household: recipes, plans, grocery lists and accounts. Whoever has the file can read all of it, so keep it somewhere private.">
        <Row onClick={() => run('download', api.downloadBackup, 'The backup was not downloaded.')} disabled={!!busy}>
          {busy === 'download' ? 'Preparing…' : 'Download Backup'}
        </Row>
        <Row onClick={() => picker.current?.click()} disabled={!!busy}>Restore From a File…</Row>
      </Group>
      <input ref={picker} type="file" accept=".zip,application/zip" aria-label="Backup file" className="hidden"
        onChange={(e) => { const file = e.target.files?.[0]; if (file) setChoice({ file }); e.target.value = '' }} />
      {problem && <p role="alert" className="px-4 text-subhead text-red">{problem}</p>}

      {cloud && !cloud.isSetUp && (
        <Group title="Backblaze B2" footer={<>Backs up every day to your own storage, so nothing is lost with this computer. <a href={GUIDE} target="_blank" rel="noreferrer" className="text-tint">How to set it up</a></>}>
          <p className="px-4 py-3">
            {cloud.missing.length === 4 ? 'Not set up.' : <>Not finished. In the Aspire dashboard, {cloud.missing.map((name, i) => <Fragment key={name}>{i > 0 && ' and '}<b className="font-semibold whitespace-nowrap">{name}</b></Fragment>)} still {cloud.missing.length === 1 ? 'needs' : 'need'} a value.</>}
          </p>
        </Group>
      )}
      {cloud?.isSetUp && (
        <Group title="Backblaze B2" footer="Made every day while the app runs. The last 30 days are kept, then one for each month, for a year.">
          <div className="px-4 py-3">
            <p>{newest ? `Last backup: ${when(newest.madeAt)}` : 'No backup yet.'}</p>
            <p className="text-subhead text-secondary">In the bucket {cloud.bucket}</p>
            {cloud.problem && <p role="alert" className="pt-1 text-subhead text-red">{cloud.problem}</p>}
          </div>
          <Row onClick={() => run('send', async () => { try { await api.backUpNow() } finally { await load() } }, 'The backup did not reach Backblaze.')} disabled={!!busy}>
            {busy === 'send' ? 'Backing Up…' : 'Back Up Now'}
          </Row>
          {(all ? stored : stored.slice(0, FEW)).map((b) => (
            <button key={b.name} type="button" onClick={() => setChoice({ stored: b })} className="flex min-h-12 w-full items-center gap-3 px-4 py-2 text-left">
              <span className="min-w-0 flex-1">
                {when(b.madeAt)}
                {!b.fromHere && <span className="block text-footnote text-secondary">From another copy of the app</span>}
              </span>
              <span className="text-secondary">{size(b.bytes)}</span>
              <Icon name="right" className="size-4 text-secondary" />
            </button>
          ))}
          {!all && stored.length > FEW && <Row onClick={() => setAll(true)}>Show All {stored.length}</Row>}
        </Group>
      )}

      {choice && <RestoreSheet choice={choice} backblaze={!!cloud?.isSetUp} onClose={() => setChoice(undefined)} />}
    </>
  )
}

function Row({ onClick, disabled, children }: { onClick: () => void; disabled?: boolean; children: ReactNode }) {
  return <button type="button" onClick={onClick} disabled={disabled} className="block min-h-12 w-full px-4 text-left text-tint disabled:text-secondary">{children}</button>
}

/** Says what is in the backup and what is lost, before anything happens. */
function RestoreSheet({ choice, backblaze, onClose }: { choice: Choice; backblaze: boolean; onClose: () => void }) {
  const [summary, setSummary] = useState<BackupSummary>()
  const [state, setState] = useState<'asking' | 'downloading' | 'restoring' | 'done'>('asking')
  const [problem, setProblem] = useState('')
  const [saveFirst, setSaveFirst] = useState(backblaze)

  useEffect(() => {
    let closed = false
    const check = 'file' in choice ? api.checkBackupFile(choice.file) : api.checkStoredBackup(choice.stored.name)
    check.then((s) => { if (!closed) setSummary(s) }).catch((e: Error) => { if (!closed) setProblem(e.message) })
    return () => { closed = true }
  }, [choice])

  async function restore() {
    setState('restoring'); setProblem('')
    try {
      await ('file' in choice ? api.restoreBackupFile(choice.file, saveFirst) : api.restoreStoredBackup(choice.stored.name, saveFirst))
      setState('done')
    } catch (e) {
      const unsaved = saveFirst && e instanceof HttpError && e.status === 502   // then it's their choice to go on without
      setProblem(`${unsaved ? 'Nothing was changed, because what is here now could not go to Backblaze first.' : 'Nothing was changed.'} ${e instanceof Error ? e.message : ''}`)
      if (unsaved) setSaveFirst(false)
      setState('asking')
    }
  }

  async function download(get: () => Promise<void>) {
    setState('downloading'); setProblem('')
    try { await get() } catch { setProblem('The backup was not downloaded. Please try again.') }
    setState('asking')
  }

  const done = state === 'done'
  const busy = state === 'restoring' || state === 'downloading'
  return (
    <Sheet title={done ? 'Restored' : 'Restore This Backup?'} onClose={done ? signOut : busy ? () => {} : onClose} closeOnBackdrop={false}>
      <div className="space-y-4 overflow-y-auto px-4 pb-6">
        {summary && (
          <dl className="card divide-y divide-line">
            <Fact name="Made">{when(summary.madeAt)}</Fact>
            <Fact name={summary.households.length === 1 ? 'Household' : 'Households'}>{summary.households.join(', ')}</Fact>
            <Fact name="Recipes">{summary.recipes}</Fact>
            <Fact name="Planned Weeks">{summary.weeks}</Fact>
          </dl>
        )}
        {done ? (
          <>
            <p className="px-1">The app is back to how it was then. Sign in with the email and password you had on that day.</p>
            <button type="button" onClick={signOut} className="btn min-h-13 w-full bg-tint-fill text-white">Sign In</button>
          </>
        ) : (
          <>
            {!summary && !problem && <p className="px-1 text-secondary">Reading the backup…</p>}
            {summary && (
              <p className="px-1">
                It replaces everything in the app, for every household. What was added since then is gone, and passwords and links are the ones from that day.
                {saveFirst && ' What is here now goes to Backblaze first, so you can go back.'}
              </p>
            )}
            {problem && <p role="alert" className="px-1 text-red">{problem}</p>}
            <div className="space-y-2">
              {summary && (
                <button type="button" onClick={restore} disabled={busy} className="btn min-h-13 w-full bg-fill text-red">
                  {state === 'restoring' ? 'Restoring…' : backblaze && !saveFirst ? 'Replace Without Saving' : 'Replace Everything'}
                </button>
              )}
              {summary && !saveFirst && <button type="button" onClick={() => download(api.downloadBackup)} disabled={busy} className="btn min-h-13 w-full bg-fill text-tint">Download What’s Here Now</button>}
              {summary && 'stored' in choice && <button type="button" onClick={() => download(() => api.downloadStoredBackup(choice.stored.name))} disabled={busy} className="btn min-h-13 w-full bg-fill text-tint">Download This Backup</button>}
              <button type="button" onClick={onClose} disabled={busy} className="btn min-h-13 w-full bg-tint-fill text-white">{summary ? 'Change Nothing' : 'Close'}</button>
            </div>
          </>
        )}
      </div>
    </Sheet>
  )
}

function Fact({ name, children }: { name: string; children: ReactNode }) {
  return (
    <div className="flex min-h-11 items-center justify-between gap-4 px-4 py-2">
      <dt className="text-secondary">{name}</dt>
      <dd className="text-right">{children}</dd>
    </div>
  )
}

const when = (at: string) => new Date(at).toLocaleString(undefined, { month: 'short', day: 'numeric', year: 'numeric', hour: 'numeric', minute: '2-digit' })
const size = (bytes: number) => bytes < 1_000_000 ? `${Math.max(1, Math.round(bytes / 1000))} KB` : `${(bytes / 1_000_000).toFixed(1)} MB`
