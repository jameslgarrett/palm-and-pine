import { useCallback, useEffect, useState } from 'react'
import { Link, useSearchParams } from 'react-router'
import { api, type EnrichResult, type RecipeSummary } from '../api'
import { FoodImage } from '../foodImage'
import { fmtMins, TIME_OPTIONS, totalMins } from '../time'
import { Icon } from '../Icon'
import { Chip, Note, Page, PopUp, SearchField } from '../ui'
import { useAnswer } from '../useAnswer'
import { hostOf } from '../hostOf'
import { parseIso } from '../dates'
import { AddRecipeSheet } from '../AddRecipeSheet'
import { SEARCH_RECIPES, UseUpChip, WhyFound } from '../recipeSearch'

const NO_FAVORITES: ReadonlySet<string> = new Set()

export default function Recipes() {
  const [q, setQ] = useState('')
  const [protein, setProtein] = useState('')
  const [maxMinutes, setMaxMinutes] = useState(0)
  const [cookedFrom, setCookedFrom] = useState('')
  const [cookedTo, setCookedTo] = useState('')
  const [showDates, setShowDates] = useState(false)
  const [favsOnly, setFavsOnly] = useState(false)
  const [sp] = useSearchParams()
  const [useUp, setUseUp] = useState(sp.has('useUp'))   // from Use Up First on This Week
  const [sort, setSort] = useState<'name' | 'quick' | 'carbs' | 'recent' | 'most'>('name')
  const [proteins, setProteins] = useState<string[]>([])
  const [myFavs, showFavs] = useAnswer(NO_FAVORITES)
  const [all, setAll] = useState<RecipeSummary[] | null>(null)   // null while loading
  const [reload, setReload] = useState(0)
  const [adding, setAdding] = useState(false)
  const [filling, setFilling] = useState(false)
  const [fillMsg, setFillMsg] = useState('')

  const loadFavs = useCallback(() => showFavs(api.myFavorites().then((ids) => new Set(ids))), [showFavs])
  useEffect(() => {
    api.recipeProteins().then(setProteins).catch(() => setProteins([]))
    loadFavs().catch(() => {})
  }, [loadFavs])

  useEffect(() => {
    let ignore = false   // set when the search changes, so that a late answer doesn't replace the new one's
    const t = setTimeout(() => {
      api.recipes({
        query: q || undefined, protein: protein || undefined,
        maxMinutes: maxMinutes || undefined, cookedFrom: cookedFrom || undefined, cookedTo: cookedTo || undefined, useUp,
      })
        .catch(() => [])
        .then((found) => { if (!ignore) setAll(found) })
    }, 200)
    return () => { ignore = true; clearTimeout(t) }
  }, [q, protein, maxMinutes, cookedFrom, cookedTo, useUp, reload])

  const filtered = (all ?? []).filter((r) => !favsOnly || myFavs.has(r.id))
  const items = [...filtered].sort((a, b) => {
    if (sort === 'quick') return (totalMins(a) || 9999) - (totalMins(b) || 9999)
    if (sort === 'carbs') return (a.nutrition?.carbs ?? 9999) - (b.nutrition?.carbs ?? 9999)   // the ones nobody knows last
    if (sort === 'most') return b.timesCooked - a.timesCooked
    if (sort === 'recent') return (b.lastCooked ?? '').localeCompare(a.lastCooked ?? '')
    // What uses up the most first, and what is called like that before what only has it inside.
    return (b.usesUp?.length ?? 0) - (a.usesUp?.length ?? 0) || Number(!!a.with?.length) - Number(!!b.with?.length) || a.name.localeCompare(b.name)
  })

  async function toggleFav(id: string) {
    try { await api.toggleFavorite(id); await loadFavs() } catch { /* the heart stays as it was */ }
  }

  const plural = (n: number, word: string) => `${n} ${word}${n === 1 ? '' : 's'}`
  const incomplete = all?.some((r) => r.sourceUrl && (!r.cookMinutes || !r.pageReadAt))

  // Look up missing times, nutrition and photos on each recipe's source page, a batch at a time so progress shows.
  async function fillIn() {
    setFilling(true)
    setFillMsg('Checking recipe pages…')
    let scanned = 0, times = 0, images = 0, nutrition = 0
    let next: string | null = null
    try {
      do {
        const r: EnrichResult = await api.enrichRecipes(next)
        scanned += r.scanned; times += r.times; images += r.images; nutrition += r.nutrition; next = r.next
        if (next) setFillMsg(`Checked ${plural(scanned, 'recipe')} so far…`)
      } while (next)
      const found = [times && `times for ${times}`, nutrition && `nutrition for ${nutrition}`, images && plural(images, 'photo')].filter(Boolean)
      setFillMsg(`Checked ${plural(scanned, 'recipe')}: ${found.length ? `added ${found.join(', ')}.` : 'nothing new on their pages.'}`)
    } catch {
      setFillMsg('Something went wrong before every recipe was checked. Please try again.')
    } finally {
      setFilling(false)
      setReload((n) => n + 1)
    }
  }

  const filtersActive = protein || maxMinutes || cookedFrom || cookedTo || favsOnly || useUp

  return (
    <Page title="Recipes" actions={
      <button type="button" onClick={() => setAdding(true)} aria-label="Add a recipe" title="Add a recipe" className="icon-btn bg-fill text-tint"><Icon name="plus" /></button>
    }>
      <div className="space-y-2">
        <SearchField label={SEARCH_RECIPES} value={q} onChange={setQ} />
        <div className="flex flex-wrap items-center gap-2">
          <PopUp label="Protein" value={protein} onChange={setProtein} active={!!protein}>
            <option value="">All Proteins</option>
            {proteins.map((p) => <option key={p} value={p}>{p}</option>)}
          </PopUp>
          <PopUp label="Total time" value={maxMinutes} onChange={(v) => setMaxMinutes(Number(v))} active={maxMinutes > 0}>
            {TIME_OPTIONS.map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
          </PopUp>
          <Chip on={favsOnly} onClick={() => setFavsOnly((v) => !v)}><Icon name="heart" filled={favsOnly} className="size-4" />My Favorites</Chip>
          <UseUpChip on={useUp} onClick={() => setUseUp((v) => !v)} />
          <PopUp label="Sort by" value={sort} onChange={(v) => setSort(v as typeof sort)}>
            <option value="name">A–Z</option>
            <option value="quick">Quickest</option>
            {all?.some((r) => r.nutrition?.carbs != null) && <option value="carbs">Fewest Carbs</option>}
            <option value="recent">Recently Cooked</option>
            <option value="most">Most Cooked</option>
          </PopUp>
          <Chip on={showDates} onClick={() => { if (showDates) { setCookedFrom(''); setCookedTo('') } setShowDates(!showDates) }}>
            <Icon name="calendar" className="size-4" />Date Cooked
          </Chip>
          {filtersActive && (
            <button type="button" onClick={() => { setProtein(''); setMaxMinutes(0); setCookedFrom(''); setCookedTo(''); setShowDates(false); setFavsOnly(false); setUseUp(false) }}
              className="btn px-3 text-subhead text-tint">Clear</button>
          )}
        </div>
        {showDates && (
          <div className="grid max-w-md grid-cols-2 gap-2 text-footnote font-semibold text-secondary">
            <label>Cooked From
              <input type="date" value={cookedFrom} onChange={(e) => setCookedFrom(e.target.value)} className="field mt-1 appearance-none font-normal text-label" />
            </label>
            <label>Cooked To
              <input type="date" value={cookedTo} onChange={(e) => setCookedTo(e.target.value)} className="field mt-1 appearance-none font-normal text-label" />
            </label>
          </div>
        )}
      </div>

      <div className="flex flex-wrap items-center justify-between gap-x-3 text-footnote text-secondary">
        <span>{all ? plural(items.length, 'recipe') : 'Loading…'}</span>
        <span role="status">{fillMsg}</span>
        {(incomplete || filling) && (
          <button type="button" onClick={fillIn} disabled={filling} className="tap gap-1.5 text-subhead text-tint disabled:opacity-50"
            title="Look up missing times, nutrition and photos on each recipe's web page">
            {filling ? 'Filling In…' : 'Fill In Missing Details'}
          </button>
        )}
      </div>

      <div className="grid grid-cols-2 gap-4 sm:grid-cols-3">
        {items.map((r) => {
          const fav = myFavs.has(r.id)
          return (
            <article key={r.id} className="card relative overflow-hidden">
              <button type="button" onClick={() => toggleFav(r.id)} aria-label={`Favorite ${r.name}`} aria-pressed={fav}
                className={`icon-btn glass absolute top-2 right-2 z-10 ${fav ? 'text-pink' : 'text-label'}`}>
                <Icon name="heart" filled={fav} />
              </button>
              <Link to={`/cook/${r.id}`} className="block">
                <FoodImage recipe={r} className="h-36" emojiClass="text-6xl" />
                <div className="space-y-0.5 p-3 text-footnote text-secondary">
                  <div className="text-body font-semibold text-label">{r.name}</div>
                  <div>{totalMins(r) > 0 ? fmtMins(totalMins(r)) : 'Quick'}{r.primaryProtein ? ` · ${r.primaryProtein}` : ''}{r.nutrition?.carbs != null ? ` · ${r.nutrition.carbs}\u00a0g\u00a0carbs` : ''}</div>
                  <WhyFound recipe={r} />
                  <div>{r.lastCooked ? `Cooked ${r.timesCooked}× · last ${parseIso(r.lastCooked).toLocaleDateString()}` : 'Not cooked yet'}</div>
                  {r.sourceUrl && <div className="truncate">{hostOf(r.sourceUrl)}</div>}
                  {r.favoritedBy && r.favoritedBy.length > 0 && (
                    <div className="flex items-center gap-1 text-pink"><Icon name="heart" filled className="size-3" />{r.favoritedBy.join(', ')}</div>
                  )}
                </div>
              </Link>
            </article>
          )
        })}
      </div>
      {all && items.length === 0 && <Note>{filtersActive || q ? 'No recipes match. Try adjusting the filters.' : 'No recipes yet. Tap + to add one.'}</Note>}
      {adding && <AddRecipeSheet onClose={() => setAdding(false)} />}
    </Page>
  )
}
