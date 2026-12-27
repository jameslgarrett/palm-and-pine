import { useEffect, useState, type ReactNode } from 'react'
import { api, type RecipeSummary } from './api'
import { FoodImage } from './foodImage'
import { fmtMins, TIME_OPTIONS, totalMins } from './time'
import { Icon } from './Icon'
import { Chip, Note, PopUp, SearchField, Sheet } from './ui'
import { SEARCH_RECIPES, UseUpChip, WhyFound } from './recipeSearch'

// Searchable / filterable recipe picker. Calls onPick(recipeId, name) when a recipe is chosen. `first` is above the recipes.
export function RecipePickerModal({ title, first, onPick, onClose }: {
  title: string
  first?: ReactNode
  onPick: (recipeId: string, name: string) => void
  onClose: () => void
}) {
  const [q, setQ] = useState('')
  const [protein, setProtein] = useState('')
  const [maxMinutes, setMaxMinutes] = useState(0)
  const [favsOnly, setFavsOnly] = useState(false)
  const [useUp, setUseUp] = useState(false)
  const [proteins, setProteins] = useState<string[]>([])
  const [myFavs, setMyFavs] = useState<Set<string>>(new Set())
  const [items, setItems] = useState<RecipeSummary[]>([])
  const [loaded, setLoaded] = useState(false)

  useEffect(() => {
    api.recipeProteins().then(setProteins).catch(() => {})
    api.myFavorites().then((ids) => setMyFavs(new Set(ids))).catch(() => {})
  }, [])

  useEffect(() => {
    let ignore = false   // set when the search changes, so that a late answer doesn't replace the new one's
    const t = setTimeout(() => {
      api.recipes({ query: q || undefined, protein: protein || undefined, maxMinutes: maxMinutes || undefined, useUp })
        .catch(() => [])
        .then((found) => { if (!ignore) { setItems(found); setLoaded(true) } })
    }, 200)
    return () => { ignore = true; clearTimeout(t) }
  }, [q, protein, maxMinutes, useUp])

  const shown = favsOnly ? items.filter((r) => myFavs.has(r.id)) : items

  return (
    <Sheet title={title} onClose={onClose}>
      <div className="space-y-2 px-4 pb-3">
        <SearchField label={SEARCH_RECIPES} value={q} onChange={setQ} autoFocus={!first} />
        <div className="flex flex-wrap gap-2">
          <PopUp label="Protein" value={protein} onChange={setProtein} active={!!protein}>
            <option value="">All Proteins</option>
            {proteins.map((p) => <option key={p} value={p}>{p}</option>)}
          </PopUp>
          <PopUp label="Total time" value={maxMinutes} onChange={(v) => setMaxMinutes(Number(v))} active={maxMinutes > 0}>
            {TIME_OPTIONS.map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
          </PopUp>
          <Chip on={favsOnly} onClick={() => setFavsOnly((v) => !v)}><Icon name="heart" filled={favsOnly} className="size-4" />Favorites</Chip>
          <UseUpChip on={useUp} onClick={() => setUseUp((v) => !v)} />
        </div>
      </div>

      <div className="grid auto-rows-max grid-cols-2 gap-3 overflow-y-auto px-4 pb-5 short:overflow-visible">
        {first && !q && <div className="col-span-2 empty:hidden">{first}</div>}
        {shown.map((r) => (
          <button key={r.id} type="button" onClick={() => onPick(r.id, r.name)} className="card flex flex-col overflow-hidden text-left">
            <FoodImage recipe={r} className="h-24" emojiClass="text-4xl" />
            <div className="p-3">
              <div className="text-subhead font-semibold">{r.name}</div>
              <div className="text-footnote text-secondary">{totalMins(r) > 0 ? fmtMins(totalMins(r)) : 'Quick'}{r.primaryProtein ? ` · ${r.primaryProtein}` : ''}<WhyFound recipe={r} /></div>
            </div>
          </button>
        ))}
        {shown.length === 0 && <div className="col-span-2"><Note>{loaded ? 'No recipes match.' : 'Loading…'}</Note></div>}
      </div>
    </Sheet>
  )
}
