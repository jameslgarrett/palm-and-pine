import { useState, type ReactNode } from 'react'
import { FoodImage } from './foodImage'
import { fmtMins, TIME_OPTIONS, totalMins } from './time'
import { WhatTheySaid } from './HowWasIt'
import { carbsToo } from './nutrition'
import { Icon } from './Icon'
import { NotChecked, NotFor } from './NotFor'
import { useFoodWarnings } from './foodWarnings'
import { Chip, NoConnection, Note, PopUp, SearchField, Sheet } from './ui'
import { SEARCH_RECIPES, TagFilter, UseUpChip, WhyFound } from './recipeSearch'
import { useMyFavorites, useRecipeSearch } from './useRecipes'

// Searchable / filterable recipe picker. Calls onPick(recipeId, name) when a recipe is chosen. `first` is above the recipes. It says
// who at the meal can't eat a recipe.
export function RecipePickerModal({ title, meal, first, onPick, onClose }: {
  title: string
  meal: { date: string; slot: string }
  first?: ReactNode
  onPick: (recipeId: string, name: string) => void
  onClose: () => void
}) {
  const [q, setQ] = useState('')
  const [protein, setProtein] = useState('')
  const [tag, setTag] = useState('')
  const [maxMinutes, setMaxMinutes] = useState(0)
  const [favsOnly, setFavsOnly] = useState(false)
  const [useUp, setUseUp] = useState(false)
  const { found, unreachable, proteins, tags, tries, again } = useRecipeSearch({
    query: q || undefined, protein: protein || undefined, tag: tag || undefined, maxMinutes: maxMinutes || undefined, useUp,
  })
  const { notFor, unchecked } = useFoodWarnings(meal.date)
  const { favorites, unknown } = useMyFavorites(tries)
  const noAnswer = unreachable || (favsOnly && unknown)
  const shown = noAnswer ? [] : (found ?? []).filter((r) => !favsOnly || favorites.has(r.id))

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
          <TagFilter tags={tags} value={tag} onChange={setTag} />
          <Chip on={favsOnly} onClick={() => setFavsOnly((v) => !v)}><Icon name="heart" filled={favsOnly} className="size-4" />Favorites</Chip>
          <UseUpChip on={useUp} onClick={() => setUseUp((v) => !v)} />
        </div>
        {unchecked && !noAnswer && <NotChecked />}
      </div>

      <div className="grid auto-rows-max grid-cols-2 gap-3 overflow-y-auto px-4 pb-5 short:overflow-visible">
        {first && !q && <div className="col-span-2 empty:hidden">{first}</div>}
        {shown.map((r) => (
          <button key={r.id} type="button" onClick={() => onPick(r.id, r.name)} className="card flex flex-col overflow-hidden text-left">
            <FoodImage recipe={r} className="h-24" emojiClass="text-4xl" />
            <div className="p-3">
              <div className="text-subhead font-semibold">{r.name}</div>
              <div className="text-footnote text-secondary">{totalMins(r) > 0 ? fmtMins(totalMins(r)) : 'Quick'}{r.primaryProtein ? ` · ${r.primaryProtein}` : ''}{carbsToo(r)}<WhyFound recipe={r} /></div>
              <WhatTheySaid recipe={r} />
              <NotFor warnings={notFor(r.id, meal.date, meal.slot)} dislikesToo />
            </div>
          </button>
        ))}
        {noAnswer ? <div className="col-span-2"><NoConnection onTryAgain={again}>Without one, there are no recipes to choose from.</NoConnection></div>
          : shown.length === 0 && <div className="col-span-2"><Note>{found ? 'No recipes match.' : 'Loading…'}</Note></div>}
      </div>
    </Sheet>
  )
}
