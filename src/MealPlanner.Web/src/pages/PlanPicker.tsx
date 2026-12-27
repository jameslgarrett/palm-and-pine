import { useEffect, useMemo, useState } from 'react'
import { useNavigate, useSearchParams } from 'react-router'
import { did } from '../analytics'
import { api, type Member, type RecipeSummary } from '../api'
import { FoodImage } from '../foodImage'
import { fmtMins, TIME_OPTIONS, totalMins } from '../time'
import { addDays, iso, parseIso, thisWeek, weekRange } from '../dates'
import { WhatTheySaid } from '../HowWasIt'
import { carbsToo } from '../nutrition'
import { Icon } from '../Icon'
import { bySlot, SLOTS, type Slot } from '../slots'
import { NoConnection, Note, Page, PopUp, Problem, SearchField, Segmented } from '../ui'
import { NotChecked, NotFor } from '../NotFor'
import { useFoodWarnings } from '../foodWarnings'
import { SEARCH_RECIPES, TagFilter, UseUpChip, WhyFound } from '../recipeSearch'
import { useRecipeSearch } from '../useRecipes'

const DOW = ['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun']
export default function PlanPicker() {
  const nav = useNavigate()
  const [sp] = useSearchParams()
  const week = sp.get('week') || thisWeek()
  const days = useMemo(() => Array.from({ length: 7 }, (_, i) => iso(addDays(parseIso(week), i))), [week])

  const [q, setQ] = useState('')
  const [protein, setProtein] = useState('')
  const [tag, setTag] = useState('')
  const [maxMinutes, setMaxMinutes] = useState(0)
  const [favBy, setFavBy] = useState('')        // member id
  const [useUp, setUseUp] = useState(false)
  const [members, setMembers] = useState<Member[]>([])
  const { found: items, unreachable, proteins, tags, tries, again } = useRecipeSearch({
    query: q || undefined, protein: protein || undefined, tag: tag || undefined, maxMinutes: maxMinutes || undefined, favoritedBy: favBy || undefined, useUp,
  })

  const [chosenDay, setActiveDay] = useState(days[0])
  const activeDay = days.includes(chosenDay) ? chosenDay : days[0]   // another week starts on its Monday
  const [slot, setSlot] = useState<Slot>('Dinner')
  // chosen meals keyed by `${date}|${slot}` -> recipe
  const [chosen, setChosen] = useState<Record<string, RecipeSummary>>({})
  const { notFor, unchecked } = useFoodWarnings(days[0], days[6])
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState('')

  useEffect(() => { api.members().then(setMembers).catch(() => {}) }, [tries])

  function assign(r: RecipeSummary) {
    setChosen((prev) => ({ ...prev, [`${activeDay}|${slot}`]: r }))
    const i = days.indexOf(activeDay)
    if (slot === 'Dinner' && i >= 0 && i < 6) setActiveDay(days[i + 1])   // advance to next day
  }
  function unassign(key: string) { setChosen((prev) => { const n = { ...prev }; delete n[key]; return n }) }

  const entries = Object.entries(chosen)
    .map(([key, r]) => { const [date, s] = key.split('|'); return { key, date, slot: s, r } })
    .sort((a, b) => a.date.localeCompare(b.date) || bySlot(a, b))
  async function createPlan() {
    if (entries.length === 0) return
    setSaving(true); setError('')
    try {
      await api.createManualPlan(week, entries.map(({ date, slot, r }) =>
        ({ date, slot, recipeId: r.id, isEasyNight: r.prepMinutes > 0 && r.prepMinutes <= 20 })))
      did('week planned', 'by hand')
      nav(`/?week=${week}`)
    } catch { setError('Your plan was not created. Please try again.') } finally { setSaving(false) }
  }

  const activeName = DOW[days.indexOf(activeDay)]

  return (
    <Page title="Pick Your Week" subtitle={weekRange(week)}
      actions={<button type="button" onClick={() => nav(`/?week=${week}`)} className="btn px-3 text-tint">Cancel</button>}>
      {/* Day + slot selectors */}
      <div className="space-y-3">
        <div role="group" aria-label="Day" className="grid grid-cols-7 gap-1.5">
          {days.map((d, i) => {
            const has = SLOTS.some((s) => chosen[`${d}|${s}`])
            const on = activeDay === d
            return (
              <button key={d} type="button" onClick={() => setActiveDay(d)} aria-pressed={on} aria-label={`${DOW[i]} ${parseIso(d).getDate()}${has ? ', has a meal' : ''}`}
                className={`flex min-h-14 flex-col items-center justify-center rounded-2xl ${on ? 'bg-tint-fill text-white' : 'bg-card'}`}>
                <span className="text-footnote font-medium">{DOW[i]}</span>{' '}
                <span className="font-semibold">{parseIso(d).getDate()}</span>
                <span className={`size-1.5 rounded-full ${has ? (on ? 'bg-white' : 'bg-tint-fill') : ''}`} />
              </button>
            )
          })}
        </div>
        <div className="flex flex-wrap items-center gap-3">
          <Segmented label="Meal" value={slot} onChange={setSlot} options={SLOTS.map((s) => ({ value: s, label: s }))} />
          <span className="text-subhead text-secondary">Tap a recipe to add it to {activeName}.</span>
        </div>
      </div>

      {/* Filters */}
      <div className="space-y-2">
        <SearchField label={SEARCH_RECIPES} value={q} onChange={setQ} />
        <div className="flex flex-wrap gap-2">
          <PopUp label="Protein" value={protein} onChange={setProtein} active={!!protein}>
            <option value="">All Proteins</option>
            {proteins.map((p) => <option key={p} value={p}>{p}</option>)}
          </PopUp>
          <PopUp label="Total time" value={maxMinutes} onChange={(v) => setMaxMinutes(Number(v))} active={maxMinutes > 0}>
            {TIME_OPTIONS.map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
          </PopUp>
          <TagFilter tags={tags} value={tag} onChange={setTag} />
          <PopUp label="Favorites" value={favBy} onChange={setFavBy} active={!!favBy}>
            <option value="">Anyone’s Favorites</option>
            {members.map((m) => <option key={m.id} value={m.id}>♥ {m.name}</option>)}
          </PopUp>
          <UseUpChip on={useUp} onClick={() => setUseUp((v) => !v)} />
        </div>
        {unchecked && !unreachable && <NotChecked />}
      </div>

      {/* Recipe grid */}
      <div className="grid grid-cols-2 gap-4 sm:grid-cols-3">
        {items?.map((r) => (
          <button key={r.id} type="button" onClick={() => assign(r)} className="card relative flex flex-col overflow-hidden text-left">
            <FoodImage recipe={r} className="h-32" emojiClass="text-6xl" />
            <span className="icon-btn glass absolute top-2 right-2 size-9 text-tint"><Icon name="plus" /></span>
            <div className="p-3">
              <div className="text-subhead font-semibold">{r.name}</div>
              <div className="text-footnote text-secondary">{totalMins(r) > 0 ? fmtMins(totalMins(r)) : 'Quick'}{r.primaryProtein ? ` · ${r.primaryProtein}` : ''}{carbsToo(r)}<WhyFound recipe={r} /></div>
              <WhatTheySaid recipe={r} />
              <NotFor warnings={notFor(r.id, activeDay, slot)} dislikesToo />
              <span className="sr-only">Add to {activeName} {slot}</span>
            </div>
          </button>
        ))}
      </div>
      {unreachable ? <NoConnection onTryAgain={again}>Without one, there are no recipes to choose from.</NoConnection>
        : !items ? <Note>Loading…</Note>
        : items.length === 0 && <Note>No recipes match. Try adjusting the filters.</Note>}

      {/* Chosen summary + create */}
      {entries.length > 0 && (
        <div className="glass sticky bottom-24 z-10 space-y-2 rounded-[1.75rem] p-4 wide:bottom-4 short:static">
          <h2 className="font-semibold">Your Week</h2>
          <ul className="max-h-40 overflow-y-auto">
            {entries.map(({ key, date, slot, r }) => (
              <li key={key} className="flex items-center justify-between gap-2 text-subhead">
                <span><b className="font-semibold">{DOW[days.indexOf(date)]}</b> {slot}: {r.name}<NotFor warnings={notFor(r.id, date, slot)} /></span>
                <button type="button" onClick={() => unassign(key)} aria-label={`Remove ${r.name}`} className="icon-btn text-secondary"><Icon name="x" className="size-4" /></button>
              </li>
            ))}
          </ul>
          <button type="button" onClick={createPlan} disabled={saving} className="btn w-full bg-tint-fill text-white">
            {saving ? 'Creating…' : `Create Plan (${entries.length} Meal${entries.length === 1 ? '' : 's'})`}
          </button>
          <Problem className="text-center">{error}</Problem>
        </div>
      )}
    </Page>
  )
}
