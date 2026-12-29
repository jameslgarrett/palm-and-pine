import { useCallback, useEffect, useState } from 'react'
import { Link } from 'react-router'
import { api, type ApplianceItem } from '../api'
import { Backups } from '../Backups'
import { Households } from '../Households'
import { Icon } from '../Icon'
import { MasterAdminPage } from '../MasterAdminPage'
import { PasswordLinks } from '../PasswordLinks'
import { People } from '../People'
import { isUnreachable } from '../offline'
import { Group } from '../ui'
import { useAnswer } from '../useAnswer'

// Master-admin area — every household and platform-wide catalogs, role-gated (not the per-household settings page).
export default function Admin() {
  return <MasterAdminPage title="Master Admin" subtitle="Settings for every household. Only administrators see this." top><Areas /></MasterAdminPage>
}

function Areas() {
  const [catalog, show] = useAnswer<ApplianceItem[] | null>(null)
  const [newApp, setNewApp] = useState('')
  const [err, setErr] = useState('')

  const loadCatalog = useCallback(() => show(api.appliances()), [show])

  useEffect(() => {
    loadCatalog().catch(() => setErr('Could not load the appliances. Reload this page to try again.'))
  }, [loadCatalog])

  async function purgeImageless(force: boolean) {
    const msg = force
      ? 'Force delete: this also DELETES every plan that uses one of the removed recipes. Recipes someone added or edited are kept. Continue?'
      : 'Delete recipes that have no image and are not used by a plan? Recipes someone added or edited are kept.'
    if (!confirm(msg)) return
    setErr('')
    try {
      const r = await api.deleteImagelessRecipes(force)
      alert(`Deleted ${r.deleted} recipe(s)${force ? ` and ${r.plansDeleted} plan(s)` : `, skipped ${r.skippedInUse} still in use`}.`)
    } catch { setErr('Could not delete recipes.') }
  }

  async function addAppliance() {
    const name = newApp.trim()
    if (!name) return
    setErr('')
    try { await api.addAppliance(name); setNewApp(''); await loadCatalog() }
    catch (e) { setErr(isUnreachable(e) ? 'Could not add it. Please try again.' : 'Could not add (duplicate or not permitted).') }
  }
  async function remove(id: string) {
    setErr('')
    try { await api.deleteAppliance(id); await loadCatalog() }
    catch { setErr('Could not remove.') }
  }

  return (
    <>
      <Households />

      <People />

      <Group title="Log" footer="Who did what in Master Admin, and everything a master admin changed while signed in as somebody else.">
        <Link to="/admin/log" className="flex min-h-13 items-center gap-3 px-4 py-2">
          <Icon name="list" className="size-6 text-tint" />
          <span className="flex-1">Open the Log</span>
          <Icon name="right" className="size-4 text-secondary" />
        </Link>
      </Group>

      <Group title="Appliance Catalog" footer="The appliances every household can choose from in its settings.">
        <div className="flex flex-wrap gap-2 p-4">
          {catalog?.map((a) => (
            <span key={a.id} className="inline-flex items-center rounded-full bg-fill pl-4 text-subhead">
              {a.name}
              <button type="button" onClick={() => remove(a.id)} aria-label={`Remove ${a.name}`} className="icon-btn text-secondary"><Icon name="x" className="size-4" /></button>
            </span>
          ))}
          {catalog?.length === 0 && <span className="text-subhead text-secondary">The catalog is empty.</span>}
        </div>
        <form onSubmit={(e) => { e.preventDefault(); addAppliance() }} className="flex gap-2 p-4">
          <input value={newApp} onChange={(e) => setNewApp(e.target.value)} placeholder="Sous vide" aria-label="New appliance" className="field min-w-0 flex-1 rounded-full" />
          <button type="submit" disabled={!newApp.trim()} className="btn bg-tint-fill text-white">Add</button>
        </form>
      </Group>
      {err && <p role="alert" className="px-4 text-subhead text-red">{err}</p>}

      <PasswordLinks />

      <Backups />

      <Group title="Library Maintenance" footer="Removes recipes that have no image. Recipes someone added or edited in the app are kept. Force delete also deletes any plans that use the removed ones.">
        <button type="button" onClick={() => purgeImageless(false)} className="block min-h-12 w-full px-4 text-left text-red">Delete Unused Recipes Without Images</button>
        <button type="button" onClick={() => purgeImageless(true)} className="block min-h-12 w-full px-4 text-left text-red">Force Delete, Including Their Plans</button>
      </Group>
    </>
  )
}
