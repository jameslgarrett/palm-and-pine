import { useEffect, useState } from 'react'
import { Link } from 'react-router'
import { api, type ApplianceItem, type Profile } from '../api'
import FamilyMembers from './FamilyMembers'
import CalendarSettings from '../CalendarSettings'
import HomeViewSettings from '../HomeViewSettings'
import ClaudeDesktopSettings from '../ClaudeDesktopSettings'
import { Icon } from '../Icon'
import { somebodyElse, theirName } from '../signedInAs'
import { Chip, Group, NoConnection, Page, Placeholder, Problem } from '../ui'

export default function Settings() {
  const [p, setP] = useState<Profile | null>(null)
  const [dislikes, setDislikes] = useState('')
  const [pantry, setPantry] = useState('')
  const [catalog, setCatalog] = useState<ApplianceItem[]>([])
  const [memberCount, setMemberCount] = useState<number | null>(null)
  const [msg, setMsg] = useState('')
  const [error, setError] = useState('')
  const [carbs, setCarbs] = useState('')
  const [busy, setBusy] = useState(false)
  const [unreachable, setUnreachable] = useState(false)
  const [tries, setTries] = useState(0)

  useEffect(() => {
    let left = false   // an answer that comes late must not undo what somebody changed meanwhile
    api.getProfile().then((prof) => {
      if (left) return
      setP(prof)
      setDislikes(prof.dislikes.join(', '))
      setCarbs(prof.carbGoal ? `${prof.carbGoal}` : '')
      setPantry((prof.pantryStaples ?? []).join(', '))
    }).catch(() => { if (!left) setUnreachable(true) })
    api.members().then((m) => setMemberCount(m.length)).catch(() => {})
    api.appliances().then(setCatalog).catch(() => {})
    return () => { left = true }
  }, [tries])

  if (unreachable) return (
    <Page title="Household">
      <NoConnection onTryAgain={() => { setUnreachable(false); setTries((n) => n + 1) }}>Without one, only your grocery list works.</NoConnection>
    </Page>
  )
  if (!p) return <Placeholder title="Household">Loading…</Placeholder>

  function set<K extends keyof Profile>(key: K, value: Profile[K]) {
    setP((prev) => (prev ? { ...prev, [key]: value } : prev))
  }
  function toggleAppliance(name: string) {
    setP((prev) => {
      if (!prev) return prev
      const has = prev.appliances.includes(name)
      return { ...prev, appliances: has ? prev.appliances.filter((x) => x !== name) : [...prev.appliances, name] }
    })
  }

  async function save() {
    if (!p) return
    setBusy(true); setMsg(''); setError('')
    try {
      await api.saveProfile({
        ...p, carbGoal: Number(carbs) || 0,
        dislikes: dislikes.split(',').map((s) => s.trim()).filter(Boolean),
        pantryStaples: pantry.split(',').map((s) => s.trim()).filter(Boolean),
      })
      setMsg('Saved'); setTimeout(() => setMsg(''), 2000)
    } catch { setError('Your settings were not saved. Please try again.') } finally { setBusy(false) }
  }

  const toggles: { label: string; k: 'lowCarb' | 'includeLunch' | 'includeBreakfast' | 'storeBrandByDefault' }[] = [
    { label: 'Low-Carb', k: 'lowCarb' },
    { label: 'Plan Lunches (Leftovers)', k: 'includeLunch' },
    { label: 'Plan Breakfast', k: 'includeBreakfast' },
    { label: 'Store Brand by Default', k: 'storeBrandByDefault' },
  ]

  return (
    <Page title="Household">
      <Group footer={`These preferences shape every plan for this household.${memberCount !== null ? ` Household size: ${memberCount}, from the family members below.` : ''}`}>
        {toggles.map(({ label, k }) => (
          <label key={k} className="flex min-h-13 cursor-pointer items-center justify-between gap-3 px-4 py-2">
            {label}
            <input type="checkbox" role="switch" checked={p[k]} onChange={(e) => set(k, e.target.checked)} className="switch" />
          </label>
        ))}
      </Group>

      <Group footer="The most carbs that a day’s planned meals should come to, for one person. Leave it empty for no goal.">
        <label className="flex min-h-13 items-center justify-between gap-3 px-4">
          Carb Goal
          <span className="flex items-center gap-1.5 text-tint">
            <input inputMode="numeric" value={carbs} maxLength={3} placeholder="None" onChange={(e) => setCarbs(e.target.value.replace(/\D/g, ''))} className="min-h-11 w-16 bg-transparent text-right" />
            {carbs && 'g a day'}
          </span>
        </label>
      </Group>

      <Group footer={<>Dinner reminders count back from this time. Each person turns them on under <Link to="/me" className="link">Your Profile</Link>.</>}>
        <label className="flex min-h-13 items-center justify-between gap-3 px-4">
          Dinner Time
          <input type="time" value={p.dinnerTime.slice(0, 5)} onChange={(e) => e.target.value && set('dinnerTime', e.target.value)} className="min-h-11 bg-transparent text-right text-tint" />
        </label>
      </Group>

      <Group title="Appliances We Have">
        <div className="flex flex-wrap gap-2 p-4">
          {catalog.map((a) => (
            <Chip key={a.id} on={p.appliances.includes(a.name)} onClick={() => toggleAppliance(a.name)}>{a.name}</Chip>
          ))}
          {catalog.length === 0 && <span className="text-subhead text-secondary">No appliances in the catalog yet.</span>}
        </div>
      </Group>

      <Group title={<label htmlFor="dislikes">Dietary Restrictions &amp; Dislikes</label>} footer="Separate with commas. Avoided when planning.">
        <input id="dislikes" value={dislikes} onChange={(e) => setDislikes(e.target.value)} placeholder="Shellfish, cilantro, pork" className="row-field field-sizing-content" />
      </Group>

      <Group title={<label htmlFor="pantry">Pantry Staples</label>} footer="Separate with commas. These are marked as already have on the shopping list, so you don’t buy them again.">
        <textarea id="pantry" value={pantry} onChange={(e) => setPantry(e.target.value)} rows={3} placeholder="Salt, pepper, olive oil, garlic powder" className="row-field field-sizing-content" />
      </Group>

      <Group title={<label htmlFor="sales-ad">Weekly Sales Ad Link</label>} footer="Planning favors ingredients that are on sale.">
        <input id="sales-ad" type="url" value={p.salesAdUrl ?? ''} onChange={(e) => set('salesAdUrl', e.target.value)} placeholder="https://" className="row-field field-sizing-content" />
      </Group>

      <Group title={<label htmlFor="notes">Notes for the Planner</label>} footer="Claude Desktop also reads these when it builds an order.">
        <textarea id="notes" value={p.notes ?? ''} onChange={(e) => set('notes', e.target.value)} rows={3} placeholder="We love Mexican, kid-friendly Fridays" className="row-field field-sizing-content" />
      </Group>

      <div className="space-y-2">
        <button type="button" onClick={save} disabled={busy} className="btn min-h-13 w-full bg-tint-fill text-white">{busy ? 'Saving…' : 'Save Settings'}</button>
        <p role="status" className="text-center text-subhead text-green">{msg}</p>
        <Problem className="text-center">{error}</Problem>
      </div>

      <CalendarSettings />
      {somebodyElse ? <p className="px-4 text-footnote text-secondary">The kitchen link and the key for Claude Desktop are only for {theirName}, so they aren’t shown here.</p>
        : <><HomeViewSettings /><ClaudeDesktopSettings /></>}
      <FamilyMembers />

      <Group title="Shopping" footer="Where you buy what, and what you buy again and again, go into your grocery list.">
        <Link to="/stores" className="flex min-h-13 items-center gap-3 px-4 py-2">
          <Icon name="cart" className="size-6 text-tint" />
          <span className="flex-1">Stores</span>
          <Icon name="right" className="size-4 text-secondary" />
        </Link>
        <Link to="/regular-items" className="flex min-h-13 items-center gap-3 px-4 py-2">
          <Icon name="refresh" className="size-6 text-tint" />
          <span className="flex-1">Regular Items</span>
          <Icon name="right" className="size-4 text-secondary" />
        </Link>
        <Link to="/spending" className="flex min-h-13 items-center gap-3 px-4 py-2">
          <Icon name="bag" className="size-6 text-tint" />
          <span className="flex-1">What You Spend</span>
          <Icon name="right" className="size-4 text-secondary" />
        </Link>
      </Group>

      <Group title="Company" footer="People you have over for dinner. Their dinners are planned for everyone at the table, and to what they eat.">
        <Link to="/guests" className="flex min-h-13 items-center gap-3 px-4 py-2">
          <Icon name="people" className="size-6 text-tint" />
          <span className="flex-1">Guests</span>
          <Icon name="right" className="size-4 text-secondary" />
        </Link>
      </Group>

      <Group title="Drinks" footer="Everything you have to pour or mix with. Pair a drink with a recipe, and the suggestions start from here.">
        <Link to="/bar" className="flex min-h-13 items-center gap-3 px-4 py-2">
          <Icon name="glass" className="size-6 text-tint" />
          <span className="flex-1">Home Bar</span>
          <Icon name="right" className="size-4 text-secondary" />
        </Link>
      </Group>
    </Page>
  )
}
