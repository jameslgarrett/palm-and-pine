import { useCallback, useEffect, useState } from 'react'
import { Link } from 'react-router'
import { api, HttpError, type BarItem, type BarShelf } from '../api'
import { SHELVES } from '../drinks'
import { Icon } from '../Icon'
import { Group, Note, Page } from '../ui'
import { useAnswer } from '../useAnswer'

/** Everything the household has to pour or to mix with. Drinks for a recipe are suggested from it. */
export default function Bar() {
  const [items, show] = useAnswer<BarItem[] | null>(null)
  const [text, setText] = useState('')
  const [busy, setBusy] = useState(false)
  const [msg, setMsg] = useState('')
  const [error, setError] = useState('')

  const load = useCallback(() => show(api.bar()), [show])
  useEffect(() => { load().catch(() => setError('Could not load your bar. Reload this page to try again.')) }, [load])

  async function run(action: () => Promise<string | void>) {
    setBusy(true); setMsg(''); setError('')
    try { setMsg((await action()) ?? ''); await load() }
    catch (e) { setError(e instanceof HttpError && e.status === 400 ? e.message : 'That didn’t work. Please try again.') }
    finally { setBusy(false) }
  }
  const add = () => run(async () => {
    const { added, alreadyThere } = await api.addToBar(text)
    setText('')
    return [added > 0 && `Added ${added}.`, alreadyThere > 0 && `${alreadyThere} ${alreadyThere === 1 ? 'was' : 'were'} there already.`].filter(Boolean).join(' ')
  })

  return (
    <Page title="Home Bar" subtitle="Everything you have to pour or mix with">
      <Link to="/settings" className="tap inline-flex items-center gap-1 text-tint"><Icon name="left" className="size-4" />Household</Link>
      <p className="px-1 text-subhead text-secondary">
        List your bottles, mixers and garnishes. When you pair a drink with a recipe, the suggestions say what you can make
        from here, and what is only one or two things away.
      </p>
      <form onSubmit={(e) => { e.preventDefault(); add() }} className="card space-y-2 p-4">
        <textarea value={text} onChange={(e) => setText(e.target.value)} rows={2} aria-label="What you have" maxLength={4000}
          placeholder="Gin, Campari, sweet vermouth, tonic water, limes" className="field field-sizing-content min-h-20" />
        <div className="flex items-center justify-between gap-3">
          <p className="text-footnote text-secondary">One thing or a whole list, with commas or on lines of their own.</p>
          <button type="submit" disabled={busy || !text.trim()} className="btn bg-tint-fill text-white">Add</button>
        </div>
      </form>
      <div role="status" className="px-1 text-subhead text-green empty:hidden">{msg}</div>
      {error && <p role="alert" className="px-1 text-subhead text-red">{error}</p>}

      {items?.length === 0 && <Note>Nothing here yet. Add what you have above.</Note>}
      {SHELVES.map(({ shelf, label }) => {
        const here = items?.filter((i) => i.shelf === shelf) ?? []
        return here.length > 0 && (
          <Group key={shelf} title={label}>
            {here.map((i) => (
              <div key={i.id} className="flex min-h-12 items-center gap-1 pl-4">
                <span className="min-w-0 flex-1 break-words py-2">{i.name}</span>
                {/* The picker of the phone or the browser, behind an icon. Each thing is put on a shelf by its name, which can be wrong. */}
                <span className="icon-btn relative text-secondary">
                  <Icon name="upDown" className="size-4" />
                  <select aria-label={`Shelf for ${i.name}`} value={i.shelf} disabled={busy}
                    onChange={(e) => run(async () => { await api.moveBarItem(i.id, e.target.value as BarShelf) })} className="absolute inset-0 cursor-pointer opacity-0">
                    {SHELVES.map((s) => <option key={s.shelf} value={s.shelf}>{s.label}</option>)}
                  </select>
                </span>
                <button type="button" onClick={() => run(async () => { await api.removeBarItem(i.id) })} disabled={busy} aria-label={`Remove ${i.name}`} className="icon-btn text-secondary">
                  <Icon name="x" className="size-4" />
                </button>
              </div>
            ))}
          </Group>
        )
      })}
    </Page>
  )
}
