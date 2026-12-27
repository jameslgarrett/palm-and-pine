import { useCallback, useEffect, useState } from 'react'
import { Link } from 'react-router'
import { api, HttpError, type DrinkPairing, type DrinkSuggestions, type SuggestedDrink } from './api'
import { weekRange } from './dates'
import { KINDS, listed } from './drinks'
import { Icon } from './Icon'
import { Spinner } from './Spinner'
import { Group, Sheet } from './ui'
import { useAnswer } from './useAnswer'

/** The drinks a household keeps with a recipe, and the way to more of them. */
export function ToDrink({ recipeId, recipeName, mealId }: { recipeId: string; recipeName: string; mealId: string | null }) {
  const [kept, show] = useAnswer<DrinkPairing[] | null>(null)
  const [choosing, setChoosing] = useState(false)
  const [error, setError] = useState('')

  const load = useCallback(() => show(api.pairings(recipeId).catch(() => null)), [recipeId, show])
  useEffect(() => { load() }, [load])

  async function remove(p: DrinkPairing) {
    setError('')
    try { await api.removePairing(p.id); await load() }
    catch { setError('That was not removed. Please try again.') }
  }

  if (!kept) return null
  return (
    <>
      <Group title="To Drink" footer="Suggestions start from your home bar, and from who is at the table.">
        {kept.map((p) => (
          <div key={p.id} className="flex items-start gap-1 py-3 pl-4">
            <div className="min-w-0 flex-1 space-y-1">
              <p><span className="font-semibold">{p.name}</span> <span className="text-footnote text-secondary">{KINDS[p.kind]}</span></p>
              {p.why && <p className="text-subhead text-secondary">{p.why}</p>}
              {p.ingredients.length > 1 && <p className="text-subhead">{p.ingredients.join(', ')}</p>}
              {p.method && <p className="text-subhead">{p.method}</p>}
            </div>
            <button type="button" onClick={() => remove(p)} aria-label={`Remove ${p.name}`} className="icon-btn text-secondary"><Icon name="x" className="size-4" /></button>
          </div>
        ))}
        <button type="button" onClick={() => setChoosing(true)} className="flex min-h-13 w-full items-center gap-3 px-4 text-left text-tint">
          <Icon name="glass" className="size-6" />Pair a Drink
        </button>
        {error && <p role="alert" className="px-4 py-3 text-subhead text-red">{error}</p>}
      </Group>
      {choosing && <PairDrinkSheet recipeId={recipeId} recipeName={recipeName} mealId={mealId} kept={kept} onKept={load} onClose={() => setChoosing(false)} />}
    </>
  )
}

/** Asks for suggestions as soon as it opens, and shows them in three groups. A drink is kept with the recipe by its button. */
function PairDrinkSheet({ recipeId, recipeName, mealId, kept, onKept, onClose }: {
  recipeId: string; recipeName: string; mealId: string | null; kept: DrinkPairing[]; onKept: () => Promise<unknown>; onClose: () => void
}) {
  const [found, setFound] = useState<DrinkSuggestions | null>(null)
  const [ask, setAsk] = useState<{ seen: string[]; again: number }>({ seen: [], again: 0 })   // `seen`: what "Suggest Others" asks for others than
  const [error, setError] = useState('')
  const [keeping, setKeeping] = useState('')

  useEffect(() => {
    // Every question counts toward somebody's Claude plan. Closing the sheet takes it back, and the timer leaves out the one that
    // React would ask extra: in development, which is how the app runs at home, it starts every effect twice.
    const asking = new AbortController()
    const start = setTimeout(() => {
      api.suggestPairings(recipeId, mealId, ask.seen, asking.signal).then((s) => { if (!asking.signal.aborted) setFound(s) }).catch((e) => {
        if (!asking.signal.aborted) setError(e instanceof HttpError && e.status === 502
          ? `${e.message} Make sure this computer’s claude command is signed in, and try again.`
          : 'Something went wrong. Please try again.')
      })
    })
    return () => { clearTimeout(start); asking.abort() }
  }, [recipeId, mealId, ask])

  const again = () => { setError(''); setAsk({ ...ask, again: ask.again + 1 }) }
  const others = () => {
    const shown = found ? [...found.bestMatch, ...found.fromYourBar, ...found.oneOrTwoAway].map((d) => d.name) : []
    setFound(null); setError(''); setAsk({ seen: [...ask.seen, ...shown], again: ask.again })
  }

  async function keep(d: SuggestedDrink) {
    setKeeping(d.name)
    try { await api.keepPairing(recipeId, d); await onKept() }
    catch { setError(`${d.name} was not added. Please try again.`) }
    finally { setKeeping('') }
  }

  const isKept = (d: SuggestedDrink) => kept.some((p) => p.name.toLowerCase() === d.name.toLowerCase())
  const groups = found && ([
    ['The Best Match', 'What goes best with this dish, whatever is in your bar.', found.bestMatch],
    ['From Your Bar', 'You have everything for these.', found.fromYourBar],
    ['One or Two Away', 'You have most of what these take.', found.oneOrTwoAway],
  ] as const).filter(([, , drinks]) => drinks.length > 0)

  return (
    <Sheet title="Pair a Drink" onClose={onClose}>
      <div className="space-y-5 overflow-y-auto px-4 pb-6">
        {!found && !error && (
          <p role="status" className="flex items-center justify-center gap-2 py-10 text-secondary"><Spinner />Choosing drinks for {recipeName}…</p>
        )}
        {error && (
          <div className="space-y-3 py-4">
            <p role="alert" className="px-1 text-red">{error}</p>
            <button type="button" onClick={again} className="btn w-full bg-fill">Try Again</button>
          </div>
        )}
        {found && groups && (
          <>
            <div className="space-y-2 px-1 text-subhead text-secondary">
              <p>With <span className="font-semibold text-label">{recipeName}</span>{found.table.length > 0 && <>, for {listed(found.table.map((t) => t.name))}</>}.</p>
              {found.alcoholFreeOnly && (
                <p>
                  Nobody at this table has <span className="font-semibold text-label">21+</span> ticked, so these are drinks without alcohol.
                  Tick it for the adults under <Link to="/settings" className="text-tint">Household</Link> to see wine, beer and cocktails.
                </p>
              )}
              {found.barIsEmpty && (
                <p>Your home bar is empty. <Link to="/bar" className="text-tint">List what you have</Link>, and the suggestions start from it.</p>
              )}
            </div>
            {groups.length === 0 && <p className="py-6 text-center text-secondary">{ask.seen.length > 0 ? 'Nothing else comes to mind.' : 'No suggestions this time.'}</p>}
            {groups.map(([title, about, drinks]) => (
              <section key={title} aria-label={title} className="space-y-2">
                <div className="px-1">
                  <h3 className="font-semibold">{title}</h3>
                  <p className="text-footnote text-secondary">{about}</p>
                </div>
                {drinks.map((d) => (
                  <Drink key={d.name} drink={d} mealId={mealId} kept={isKept(d)} busy={keeping === d.name} onKeep={() => keep(d)} />
                ))}
              </section>
            ))}
            <button type="button" onClick={others} className="btn w-full bg-fill">Suggest Others</button>
          </>
        )}
      </div>
    </Sheet>
  )
}

function Drink({ drink: d, mealId, kept, busy, onKeep }: { drink: SuggestedDrink; mealId: string | null; kept: boolean; busy: boolean; onKeep: () => void }) {
  const have = d.ingredients.filter((i) => i.onHand)
  const need = d.ingredients.filter((i) => !i.onHand)
  // What the bar doesn't have, on its way to a grocery list. `week`: the one whose list has it, or null for the next list.
  const [toBuy, setToBuy] = useState<{ week: string | null } | 'sending' | 'failed' | null>(null)

  async function shop() {
    setToBuy('sending')
    try { setToBuy({ week: (await api.shopForDrink(need.map((i) => i.name), mealId)).weekStart }) }
    catch { setToBuy('failed') }
  }
  const bottle = (d.kind === 'Wine' || d.kind === 'Beer') && d.ingredients.length === 1   // it is what it takes, under whatever name
  return (
    <article aria-label={d.name} className="card space-y-2 p-4">
      <div className="flex items-baseline justify-between gap-3">
        <h4 className="font-semibold">{d.name}</h4>
        <span className="shrink-0 text-footnote text-secondary">{KINDS[d.kind]}</span>
      </div>
      {d.why && <p className="text-subhead text-secondary">{d.why}</p>}
      {bottle ? (
        <p className={`text-subhead ${have.length > 0 ? 'text-green' : ''}`}>{have.length > 0 ? 'In your bar' : 'Not in your bar'}</p>
      ) : (
        <dl className="space-y-1 text-subhead">
          {have.length > 0 && (
            <div>
              <dt className="inline font-semibold text-green">You have: </dt>
              <dd className="inline">{have.map((i) => (i.from ? `${i.name} (your ${i.from})` : i.name)).join(', ')}</dd>
            </div>
          )}
          {need.length > 0 && (
            <div>
              <dt className="inline font-semibold text-orange">You need: </dt>
              <dd className="inline">{need.map((i) => i.name).join(', ')}</dd>
            </div>
          )}
        </dl>
      )}
      {need.length > 0 && (toBuy && typeof toBuy === 'object' ? (
        <p role="status" className="flex items-center gap-1 text-subhead text-secondary">
          <Icon name="check" className="size-4 shrink-0" />{toBuy.week ? `On the grocery list for ${weekRange(toBuy.week)}` : 'On your next grocery list'}
        </p>
      ) : (
        <>
          <button type="button" onClick={shop} disabled={toBuy === 'sending'} className="tap flex items-center gap-1 text-subhead font-medium text-tint disabled:text-secondary">
            {toBuy === 'sending' ? <><Spinner />Adding…</> : <><Icon name="cart" className="size-4" />Add to the Grocery List</>}
          </button>
          {toBuy === 'failed' && <p role="alert" className="text-subhead text-red">That was not added. Please try again.</p>}
        </>
      ))}
      {d.method && <p className="text-subhead">{d.method}</p>}
      <button type="button" onClick={onKeep} disabled={kept || busy} className="btn w-full bg-fill text-tint disabled:text-secondary">
        {kept ? <><Icon name="check" className="size-4" />Added to the Recipe</> : busy ? <><Spinner />Adding…</> : 'Add to the Recipe'}
      </button>
    </article>
  )
}
