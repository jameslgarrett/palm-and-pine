import { useEffect, useState, type FormEvent } from 'react'
import { Link } from 'react-router'
import { api, HttpError, type UseUpItem } from './api'
import { addDays, dayLabel, iso, parseIso, today } from './dates'
import { Icon } from './Icon'
import { Group } from './ui'

/** What is left in the fridge or freezer. The next plan starts with it. `plans` changes when a plan may have changed. */
export function UseUp({ plans }: { plans: string }) {
  const [items, setItems] = useState<UseUpItem[]>()
  const [name, setName] = useState('')
  const [amount, setAmount] = useState('')
  const [useBy, setUseBy] = useState('')
  const [error, setError] = useState('')

  useEffect(() => {
    let ignore = false   // set when it is asked for again, so that a late answer doesn't replace the new one
    api.useUp().then((found) => { if (!ignore) setItems(found) }).catch(() => {})
    return () => { ignore = true }
  }, [plans])

  async function change(send: () => Promise<UseUpItem[]>) {
    setError('')
    try { setItems(await send()); return true }
    catch (e) { setError(e instanceof HttpError && e.status === 400 ? e.message : 'That was not saved. Please try again.'); return false }
  }
  async function add(e: FormEvent) {
    e.preventDefault()
    if (name.trim() && await change(() => api.addUseUp(name, amount, useBy))) { setName(''); setAmount(''); setUseBy('') }
  }

  if (!items) return null
  return (
    <div className="print:hidden">
      <Group title="Use Up First" footer="What is left in the fridge or freezer. The next plan starts with it. Once its meal is eaten, it leaves this list.">
        {items.map((i) => (
          <div key={i.id} className="flex min-h-13 items-center gap-3 py-1 pl-4">
            <span className="min-w-0 flex-1">
              <span className="block">{i.name}{i.amount && <span className="text-secondary"> · {i.amount}</span>}</span>
              {i.useBy && <UseBy day={i.useBy} inTime={!!i.meal} />}
              <span className="block text-footnote text-secondary">
                {i.meal ? `${dayLabel(i.meal.date)}: ${i.meal.recipe}`
                  : i.tooLate ? `Too late: ${i.tooLate.recipe} on ${dayLabel(i.tooLate.date)}`
                  : i.useBy && i.useBy < today() ? 'Remove it, or add it again with a new date' : 'Not planned yet'}
              </span>
            </span>
            <button type="button" onClick={() => change(() => api.removeUseUp(i.id))} aria-label={`Remove ${i.name}`} className="icon-btn text-secondary"><Icon name="x" className="size-4" /></button>
          </div>
        ))}
        {items.length > 0 && (
          <Link to="/recipes?useUp" className="flex min-h-12 items-center gap-3 px-4 text-tint">
            <span className="flex-1">Find Recipes With This Food</span><Icon name="right" className="size-4 text-secondary" />
          </Link>
        )}
        <form onSubmit={add} className="flex flex-wrap items-center gap-2 px-4 py-3">
          <input value={name} onChange={(e) => setName(e.target.value)} placeholder="Chicken thighs" aria-label="Food to use up" maxLength={100} className="field min-w-0 flex-[2] rounded-full" />
          <input value={amount} onChange={(e) => setAmount(e.target.value)} placeholder="2 lb" aria-label="How much there is" maxLength={50} className="field min-w-0 flex-1 rounded-full" />
          <label className="flex min-w-full items-center justify-between gap-2">
            <span>Use By <span className="text-footnote text-secondary">if you know it</span></span>
            <input type="date" aria-label="Use by" value={useBy} min={today()} onChange={(e) => setUseBy(e.target.value)} className="field w-auto rounded-full" />
          </label>
          <button type="submit" disabled={!name.trim()} className="btn w-full bg-tint-fill text-white">Add</button>
        </form>
        {error && <p role="alert" className="px-4 py-3 text-subhead text-red">{error}</p>}
      </Group>
    </div>
  )
}

/** Stands out while it is about to go bad and nothing is planned that uses it in time. */
function UseBy({ day, inTime }: { day: string; inTime: boolean }) {
  const [now, tomorrow] = [today(), iso(addDays(parseIso(today()), 1))]
  if (day < now) return <span className="block text-footnote text-red">Its use-by date was {dayLabel(day)}</span>
  return (
    <span className={`block text-footnote ${!inTime && day <= tomorrow ? 'text-orange' : 'text-secondary'}`}>
      Use by {day === now ? 'today' : day === tomorrow ? 'tomorrow' : dayLabel(day)}
    </span>
  )
}
