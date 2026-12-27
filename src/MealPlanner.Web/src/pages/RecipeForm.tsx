import { useEffect, useRef, useState, type KeyboardEvent, type ReactNode } from 'react'
import { useBlocker, useLocation, useNavigate, useParams } from 'react-router'
import { api, type Nutrition, type Recipe, type RecipeImport, type RecipeInput } from '../api'
import { DeleteRecipeSheet } from '../DeleteRecipeSheet'
import { hostOf } from '../hostOf'
import { Icon } from '../Icon'
import { NUTRITION } from '../nutrition'
import { isUnreachable } from '../offline'
import { RecipePhotoField } from '../RecipePhotoField'
import { Group, NoConnection, Page, Placeholder, PopUp } from '../ui'
import { ZONES, zoneLabel } from '../zones'

// What a field holds while someone types; numbers stay text until the recipe is saved.
type IngredientRow = { key: number; name: string; amount: string; category: string; optional: boolean }
type StepRow = { key: number; text: string; minutes: string }
type Form = {
  name: string; protein: string; lowCarb: boolean; prep: string; cook: string; servings: string
  ingredients: IngredientRow[]; steps: StepRow[]; notes: string; tags: string; nutrition: Record<keyof Nutrition, string>
}

const PROTEINS = ['Chicken', 'Beef', 'Pork', 'Turkey', 'Lamb', 'Fish', 'Seafood', 'Egg', 'Tofu', 'Vegetarian']

let lastKey = 0
const newIngredient = (): IngredientRow => ({ key: ++lastKey, name: '', amount: '', category: '', optional: false })
const newStep = (): StepRow => ({ key: ++lastKey, text: '', minutes: '' })
const text = (n?: number | null) => (n ? String(n) : '')
const number = (s: string) => (s.trim() ? Math.round(Number(s)) : null)

const eachPart = <T,>(value: (key: keyof Nutrition) => T) => Object.fromEntries(NUTRITION.map(({ key }) => [key, value(key)])) as Record<keyof Nutrition, T>

function toForm(r?: RecipeInput | null): Form {
  return {
    name: r?.name ?? '', protein: r?.primaryProtein ?? '', lowCarb: r?.isLowCarb ?? false,
    prep: text(r?.prepMinutes), cook: text(r?.cookMinutes), servings: text(r?.servings),
    ingredients: r?.ingredients.length
      ? r.ingredients.map((i) => ({ ...newIngredient(), name: i.name, amount: i.amount ?? '', category: i.category, optional: i.optional }))
      : [newIngredient()],
    steps: r?.steps.length ? r.steps.map((s) => ({ ...newStep(), text: s.text, minutes: text(s.timerMinutes) })) : [newStep()],
    notes: r?.notes ?? '', tags: r?.tags.join(', ') ?? '',
    nutrition: eachPart((key) => r?.nutrition?.[key]?.toString() ?? ''),   // 0 g is worth saying, unlike 0 minutes
  }
}

const toInput = (r: Recipe): RecipeInput => ({
  ...r, primaryProtein: r.primaryProtein ?? null, servings: r.defaultServings ?? null, notes: r.notes ?? null,
  sourceUrl: r.sourceUrl ?? null, imageUrl: r.imageUrl ?? null, steps: [...r.steps].sort((a, b) => a.order - b.order),
})

/** Type in a recipe, check one that was read from a web page, or change a saved one. */
export default function RecipeForm() {
  const { id } = useParams()
  const page = useLocation().state as RecipeImport | null   // set when the recipe was read from a link
  const nav = useNavigate()
  const [form, setForm] = useState<Form | null>(() => (id ? null : toForm(page?.recipe)))
  const [links, setLinks] = useState({ sourceUrl: page?.sourceUrl ?? null, imageUrl: page?.recipe?.imageUrl ?? null })
  const [savedPhoto, setSavedPhoto] = useState<string | null>(null)
  const [photo, setPhoto] = useState<{ jpeg: Blob; url: string } | 'none' | null>(null)   // null leaves it as it is saved
  const [readingPhoto, setReadingPhoto] = useState(false)
  const [newId, setNewId] = useState<string>()   // once a new recipe is saved, also when its photo isn't yet
  const [addedKey, setAddedKey] = useState(0)
  const [saving, setSaving] = useState(false)
  const [deleting, setDeleting] = useState(false)
  const [error, setError] = useState('')
  const [unreachable, setUnreachable] = useState(false)
  const [tries, setTries] = useState(0)
  const [opened, setOpened] = useState(form)   // to notice changes
  const leaving = useRef(false)

  useEffect(() => {
    if (!id) return
    let current = true   // an answer that comes late must not replace what was typed since
    api.recipe(id).then((r) => {
      if (!current) return
      const saved = toForm(toInput(r))
      setForm(saved); setOpened(saved)
      setLinks({ sourceUrl: r.sourceUrl ?? null, imageUrl: r.imageUrl ?? null })
      setSavedPhoto(r.photoUrl ?? null)
    }).catch((e) => {
      if (!current) return
      if (isUnreachable(e)) setUnreachable(true); else setError('This recipe could not be opened. It may have been deleted.')
    })
    return () => { current = false }
  }, [id, tries])

  // A recipe read from a link looks finished, but is not saved yet either.
  const unsaved = form !== opened || photo !== null || (!!page?.recipe && !newId)
  const blocker = useBlocker(() => unsaved && !leaving.current)
  useEffect(() => {
    if (blocker.state !== 'blocked') return
    const onlyThePhoto = (id ?? newId) && form === opened
    if (confirm(`Leave without saving ${onlyThePhoto ? 'the photo' : 'this recipe'}?`)) blocker.proceed(); else blocker.reset()
  }, [blocker, id, newId, form, opened])
  useEffect(() => {
    if (!unsaved) return
    const warn = (e: BeforeUnloadEvent) => { if (!leaving.current) e.preventDefault() }
    window.addEventListener('beforeunload', warn)
    return () => window.removeEventListener('beforeunload', warn)
  }, [unsaved])

  useEffect(() => {
    if (photo && photo !== 'none') return () => URL.revokeObjectURL(photo.url)
  }, [photo])

  const title = id ? 'Edit Recipe' : 'New Recipe'
  if (!form && unreachable) return (
    <Page title={title}>
      <NoConnection onTryAgain={() => { setUnreachable(false); setTries((n) => n + 1) }}>Without one, only your grocery list works.</NoConnection>
    </Page>
  )
  if (!form) return <Placeholder title={title}>{error || 'Loading…'}</Placeholder>

  const change = (part: Partial<Form>) => setForm({ ...form, ...part })
  const changeIngredient = (key: number, part: Partial<IngredientRow>) =>
    change({ ingredients: form.ingredients.map((i) => (i.key === key ? { ...i, ...part } : i)) })
  const changeStep = (key: number, part: Partial<StepRow>) =>
    change({ steps: form.steps.map((s) => (s.key === key ? { ...s, ...part } : s)) })
  function addIngredient() {
    const row = newIngredient()
    change({ ingredients: [...form!.ingredients, row] }); setAddedKey(row.key)
  }
  function addStep() {
    const row = newStep()
    change({ steps: [...form!.steps, row] }); setAddedKey(row.key)
  }
  function changePhoto(jpeg: Blob | null) {
    if (jpeg) setPhoto({ jpeg, url: URL.createObjectURL(jpeg) }); else setPhoto(savedPhoto ? 'none' : null)
  }
  // Enter would otherwise save a half-typed recipe.
  function onKeyDown(e: KeyboardEvent) {
    if (e.key === 'Enter' && e.target instanceof HTMLInputElement) e.preventDefault()
  }
  const close = () => { if (window.history.state?.idx > 0) nav(-1); else nav(id ? `/cook/${id}` : '/recipes', { replace: true }) }

  async function save() {
    if (!form) return
    setSaving(true); setError('')
    const recipe: RecipeInput = {
      name: form.name, primaryProtein: form.protein || null, isLowCarb: form.lowCarb,
      prepMinutes: number(form.prep) ?? 0, cookMinutes: number(form.cook) ?? 0, servings: number(form.servings),
      ingredients: form.ingredients.map(({ name, amount, category, optional }) => ({ name, amount, category, optional })),
      steps: form.steps.map((s) => ({ text: s.text, timerMinutes: number(s.minutes) })),
      notes: form.notes, tags: form.tags.split(','), nutrition: eachPart((key) => number(form.nutrition[key])), ...links,
    }
    let saved = id ?? newId
    let problem = 'The recipe was not saved. Check your connection and try again.'
    try {
      if (saved) await api.updateRecipe(saved, recipe); else saved = (await api.addRecipe(recipe)).id
      setNewId(saved); setOpened(form)
      problem = 'The recipe is saved, but not the change to its photo. Check your connection and tap Save Recipe again.'
      if (photo === 'none') await api.removeRecipePhoto(saved); else if (photo) await api.setRecipePhoto(saved, photo.jpeg)
      leaving.current = true
      if (id) close(); else nav(`/cook/${saved}`, { replace: true })
    } catch {
      setError(problem)
      setSaving(false)
    }
  }

  return (
    <Page title={title}
      subtitle={links.sourceUrl && (page?.recipe ? `From ${hostOf(links.sourceUrl)}. Check it before you save.` : `From ${hostOf(links.sourceUrl)}`)}
      actions={<button type="button" onClick={close} className="btn bg-fill px-4 text-subhead text-tint">Cancel</button>}>
      <form onSubmit={(e) => { e.preventDefault(); save() }} onKeyDown={onKeyDown} className="space-y-6">
        <RecipePhotoField name={form.name} webPicture={links.imageUrl} onChange={changePhoto} reading={readingPhoto} onReading={setReadingPhoto}
          photo={photo === 'none' ? null : photo?.url ?? savedPhoto} />

        <Group>
          <label className="block px-4 pt-2.5 pb-1">
            <span className="text-footnote font-semibold text-secondary">Name</span>
            <input value={form.name} onChange={(e) => change({ name: e.target.value })} required maxLength={300} autoFocus={!id && !page?.recipe}
              placeholder="Required" className="-mx-2 block min-h-9 w-[calc(100%+1rem)] rounded-xl bg-transparent px-2 focus-visible:-outline-offset-3" />
          </label>
          <Row label="Protein">
            <PopUp label="Protein" value={form.protein} onChange={(protein) => change({ protein })}>
              <option value="">Automatic</option>
              {[...PROTEINS, ...(form.protein && !PROTEINS.includes(form.protein) ? [form.protein] : [])].map((p) => <option key={p} value={p}>{p}</option>)}
            </PopUp>
          </Row>
          <label className="flex min-h-13 cursor-pointer items-center justify-between gap-3 px-4 py-2">
            Low-Carb
            <input type="checkbox" role="switch" checked={form.lowCarb} onChange={(e) => change({ lowCarb: e.target.checked })} className="switch" />
          </label>
        </Group>

        <Group title="Time and Servings">
          <Row label="Preparation"><NumberField label="Preparation minutes" unit="min" max={600} value={form.prep} onChange={(prep) => change({ prep })} /></Row>
          <Row label="Cooking"><NumberField label="Cooking minutes" unit="min" max={2880} value={form.cook} onChange={(cook) => change({ cook })} /></Row>
          <Row label="Servings"><NumberField label="Servings" min={1} max={100} value={form.servings} onChange={(servings) => change({ servings })} /></Row>
        </Group>

        <Group title="Nutrition per Serving" footer="Optional. A recipe from a link brings what its page says.">
          {NUTRITION.map(({ key, label, unit, max }) => (
            <Row key={key} label={label}>
              <NumberField label={`${label} per serving`} unit={unit} max={max} value={form.nutrition[key]} onChange={(value) => change({ nutrition: { ...form.nutrition, [key]: value } })} />
            </Row>
          ))}
        </Group>

        <Group title="Ingredients" footer="The category decides where an ingredient is listed in the recipe. Automatic goes by its name.">
          {form.ingredients.map((i, n) => (
            <div key={i.key} className="grid grid-cols-[7.5rem_1fr_auto] gap-2 px-4 py-3 sm:grid-cols-[9rem_1fr_12.5rem_auto]">
              {/* Both grow to several lines when needed, so all of it can be read. Enter in the name starts the next ingredient. */}
              <textarea value={i.amount} onChange={(e) => changeIngredient(i.key, { amount: e.target.value.replace(/\n/g, ' ') })} rows={1} maxLength={300}
                onKeyDown={(e) => { if (e.key === 'Enter') e.preventDefault() }} autoFocus={i.key === addedKey}
                aria-label={`Amount of ingredient ${n + 1}`} placeholder="Amount" className="field field-sizing-content resize-none px-2.5" />
              <textarea value={i.name} onChange={(e) => changeIngredient(i.key, { name: e.target.value.replace(/\n/g, ' ') })} rows={1} maxLength={300}
                onKeyDown={(e) => { if (e.key === 'Enter') { e.preventDefault(); addIngredient() } }}
                aria-label={`Ingredient ${n + 1}`} placeholder="Ingredient" className="field field-sizing-content resize-none px-2.5" />
              <span className="order-last col-span-3 sm:order-none sm:col-span-1">
                <PopUp label={`Category of ingredient ${n + 1}`} value={i.category} onChange={(category) => changeIngredient(i.key, { category })}>
                  <option value="">Automatic</option>
                  {ZONES.map((z) => <option key={z} value={z}>{zoneLabel(z)}</option>)}
                </PopUp>
              </span>
              <RemoveButton label={`Remove ingredient ${n + 1}`} onClick={() => change({ ingredients: form.ingredients.filter((x) => x.key !== i.key) })} />
            </div>
          ))}
          <AddButton onClick={addIngredient}>Add Ingredient</AddButton>
        </Group>

        <Group title="Steps" footer="Minutes are optional. While you cook, the step has a timer for them, or for the times in its text.">
          {form.steps.map((s, n) => (
            <div key={s.key} className="grid grid-cols-[1fr_auto] gap-2 px-4 py-3">
              <textarea value={s.text} onChange={(e) => changeStep(s.key, { text: e.target.value })} rows={2} maxLength={4000}
                autoFocus={s.key === addedKey} aria-label={`Step ${n + 1}`} placeholder={`Step ${n + 1}`} className="field field-sizing-content resize-none" />
              <RemoveButton label={`Remove step ${n + 1}`} onClick={() => change({ steps: form.steps.filter((x) => x.key !== s.key) })} />
              <NumberField label={`Minutes for step ${n + 1}`} unit="min" min={1} max={2880} value={s.minutes} onChange={(minutes) => changeStep(s.key, { minutes })} />
            </div>
          ))}
          <AddButton onClick={addStep}>Add Step</AddButton>
        </Group>

        <Group title={<label htmlFor="recipe-notes">Notes</label>}>
          <textarea id="recipe-notes" value={form.notes} onChange={(e) => change({ notes: e.target.value })} rows={3} maxLength={4000}
            placeholder="Optional" className="row-field field-sizing-content" />
        </Group>
        <Group title={<label htmlFor="recipe-tags">Tags</label>} footer="Separate with commas, such as: quick, freezer">
          <input id="recipe-tags" value={form.tags} onChange={(e) => change({ tags: e.target.value })} placeholder="Optional" className="row-field" />
        </Group>

        <div className="space-y-2">
          <button type="submit" disabled={saving || readingPhoto} className="btn min-h-13 w-full bg-tint-fill text-white">{saving ? 'Saving…' : 'Save Recipe'}</button>
          {error && <p role="alert" className="text-center text-red">{error}</p>}
        </div>
      </form>

      {id && (
        <Group>
          <button type="button" onClick={() => setDeleting(true)} className="block min-h-12 w-full px-4 text-left text-red">Delete Recipe</button>
        </Group>
      )}
      {id && deleting && (
        <DeleteRecipeSheet id={id} name={opened?.name ?? ''} onClose={() => setDeleting(false)}
          onDeleted={() => { leaving.current = true; nav('/recipes', { replace: true }) }} />
      )}
    </Page>
  )
}

function Row({ label, children }: { label: string; children: ReactNode }) {
  return <div className="flex min-h-13 items-center justify-between gap-3 px-4 py-1.5"><span>{label}</span>{children}</div>
}

function NumberField({ label, unit, min = 0, max, value, onChange }: {
  label: string; unit?: string; min?: number; max: number; value: string; onChange: (v: string) => void
}) {
  return (
    <span className="inline-flex items-center gap-2 text-secondary">
      <input type="number" inputMode="numeric" min={min} max={max} step={1} value={value} onChange={(e) => onChange(e.target.value)} aria-label={label}
        className="field w-24 text-right text-label" />
      {unit}
    </span>
  )
}

function RemoveButton({ label, onClick }: { label: string; onClick: () => void }) {
  return <button type="button" onClick={onClick} aria-label={label} className="icon-btn text-secondary"><Icon name="x" className="size-4" /></button>
}

function AddButton({ onClick, children }: { onClick: () => void; children: ReactNode }) {
  return <button type="button" onClick={onClick} className="flex min-h-12 w-full items-center gap-2 px-4 font-medium text-tint"><Icon name="plus" />{children}</button>
}
