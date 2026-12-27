import { useEffect, useState } from 'react'
import { Link } from 'react-router'
import { api, HttpError, type Store } from '../api'
import { DepartmentOrder } from '../DepartmentOrder'
import { Icon } from '../Icon'
import { Chip, Page } from '../ui'
import { ZONES, zoneLabel } from '../zones'

// `was`: its name on the server, so that what was moved to a store goes with it when it gets another name.
type Draft = Store & { key: number; was: string | null }

let lastKey = 0
const draft = (store: Store, was: string | null): Draft => ({ ...store, was, key: ++lastKey })

/** Where the household buys what. The grocery list is split by it. */
export default function Stores() {
  const [stores, setStores] = useState<Draft[] | null>(null)
  const [newName, setNewName] = useState('')
  const [changed, setChanged] = useState(false)
  const [busy, setBusy] = useState(false)
  const [msg, setMsg] = useState('')
  const [error, setError] = useState('')

  const show = (saved: Store[]) => { setStores(saved.map((s) => draft(s, s.name))); setChanged(false) }
  useEffect(() => {
    let gone = false   // a late answer must not replace what somebody typed by then
    api.stores().then((saved) => { if (!gone) show(saved) }).catch(() => { if (!gone) setError('Could not load your stores. Reload this page to try again.') })
    return () => { gone = true }
  }, [])

  function edit(next: (stores: Draft[]) => Draft[]) {
    setStores((now) => next(now ?? [])); setChanged(true); setMsg(''); setError('')
  }
  const editOne = (key: number, change: Partial<Store>) => edit((all) => all.map((s) => (s.key === key ? { ...s, ...change } : s)))

  function add() {
    if (!newName.trim()) return
    edit((all) => [...all, draft({ name: newName.trim(), categories: [], onlyInBulk: false, departments: ZONES }, null)])
    setNewName('')
  }

  async function save() {
    if (!stores) return
    setBusy(true); setMsg(''); setError('')
    try { show(await api.saveStores(stores)); setMsg('Saved. Your grocery list is sorted by these stores now.') }
    catch (e) { setError(e instanceof HttpError && e.status < 500 ? e.message : 'Could not save your stores. Please try again.') }
    finally { setBusy(false) }
  }

  return (
    <Page title="Stores" subtitle="Where you buy your groceries">
      <Link to="/settings" className="tap inline-flex items-center gap-1 text-tint"><Icon name="left" className="size-4" />Household</Link>
      <p className="px-1 text-subhead text-secondary">
        Your grocery list has a part for each of these stores. Say what you buy in each one. Whatever you don’t choose a store
        for is at the first one. Each store’s departments are in the order you walk past them.
      </p>
      {stores?.map((s, i) => (
        <section key={s.key} aria-label={s.name || 'New store'} className="card divide-y divide-line">
          <div className="flex items-center gap-1 pr-2 pl-4">
            <input value={s.name} onChange={(e) => editOne(s.key, { name: e.target.value })} aria-label="Store’s name" maxLength={60}
              className="field my-3 min-w-0 flex-1 font-semibold" />
            {i > 0 && (
              <button type="button" onClick={() => edit((all) => [...all.slice(0, i - 1), all[i], all[i - 1], ...all.slice(i + 1)])}
                aria-label={`Move ${s.name} up`} className="icon-btn text-secondary"><Icon name="arrowUp" className="size-4" /></button>
            )}
            {stores.length > 1 && (
              <button type="button" onClick={() => edit((all) => all.filter((x) => x.key !== s.key))} aria-label={`Remove ${s.name}`} className="icon-btn text-secondary">
                <Icon name="x" className="size-4" />
              </button>
            )}
          </div>
          {i === 0 ? <p className="px-4 py-3 text-secondary">Everything you don’t buy at another store</p> : (
            <>
              <div className="space-y-3 p-4">
                <div role="group" aria-label={`What you buy at ${s.name}`} className="flex flex-wrap gap-2">
                  {ZONES.map((zone) => {
                    const on = s.categories.includes(zone)
                    return <Chip key={zone} on={on} onClick={() => editOne(s.key, { categories: on ? s.categories.filter((c) => c !== zone) : [...s.categories, zone] })}>{zoneLabel(zone)}</Chip>
                  })}
                </div>
                {s.categories.length === 0 && <p className="text-footnote text-secondary">Choose what you buy here. Until then, only items you move here yourself are on its list.</p>}
              </div>
              <label className="flex min-h-13 cursor-pointer items-center justify-between gap-3 px-4 py-2">
                <span>Only 3 lb or More<span className="block text-footnote text-secondary">For a store with bulk packs</span></span>
                <input type="checkbox" role="switch" checked={s.onlyInBulk} onChange={(e) => editOne(s.key, { onlyInBulk: e.target.checked })} className="switch" />
              </label>
            </>
          )}
          <DepartmentOrder store={s.name} departments={s.departments} onChange={(departments) => editOne(s.key, { departments })} />
        </section>
      ))}
      <form onSubmit={(e) => { e.preventDefault(); add() }} className="card flex gap-2 p-4">
        <input value={newName} onChange={(e) => setNewName(e.target.value)} placeholder="Add a store" aria-label="New store’s name" maxLength={60} className="field min-w-0 flex-1 rounded-full" />
        <button type="submit" disabled={!newName.trim()} className="btn bg-fill text-tint">Add</button>
      </form>
      <div className="space-y-2">
        <button type="button" onClick={save} disabled={busy || !changed} className="btn min-h-13 w-full bg-tint-fill text-white">{busy ? 'Saving…' : 'Save Stores'}</button>
        <p role="status" className="text-center text-subhead text-green">{msg}</p>
        {error && <p role="alert" className="text-center text-subhead text-red">{error}</p>}
      </div>
    </Page>
  )
}
