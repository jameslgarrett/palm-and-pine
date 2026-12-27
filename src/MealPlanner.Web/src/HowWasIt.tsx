import { useEffect, useState } from 'react'
import { did } from './analytics'
import { api, type Opinion, type RecipeSummary, type Verdict } from './api'
import { Group, Problem, Segmented } from './ui'
import { useAnswer } from './useAnswer'

const VERDICTS: { value: Verdict; label: string }[] = [{ value: 'Again', label: 'Again' }, { value: 'Fine', label: 'Fine' }, { value: 'NotAgain', label: 'Not Again' }]

const count = (verdict: Verdict | null) => { if (verdict) did('dinner rated', verdict) }

/** Tapping what is chosen already takes it back. */
function Verdicts({ label, said, onSay }: { label: string; said: Verdict | null; onSay: (verdict: Verdict | null) => void }) {
  return <Segmented label={label} value={said} options={VERDICTS} onChange={(v) => onSay(v === said ? null : v)} className="print:hidden" />
}

/** Under a dinner that is over: one tap for whoever is signed in. */
export function HowWasIt({ recipeId, name, said, onSaid }: { recipeId: string; name: string; said: Verdict | null; onSaid: (verdict: Verdict | null) => void }) {
  const [failed, setFailed] = useState(false)
  async function say(verdict: Verdict | null) {
    setFailed(false)
    try { await api.sayHowItWas(recipeId, 'mine', verdict); onSaid(verdict); count(verdict) }
    catch { setFailed(true) }
  }
  return (
    <div className="px-4 py-2 print:hidden">
      <div className="flex flex-wrap items-center justify-between gap-x-3 gap-y-1">
        <span className="text-subhead">How was it?</span>
        <Verdicts label={`How was ${name}?`} said={said} onSay={say} />
      </div>
      <Problem className="pt-1">{failed ? 'That was not saved. Please try again.' : ''}</Problem>
    </div>
  )
}

/** On a recipe: what everybody in the household said, also for those who have no sign-in. Nothing before it was cooked. */
export function Opinions({ recipeId, cooked }: { recipeId: string; cooked: boolean }) {
  const [people, show] = useAnswer<Opinion[]>([])
  const [failed, setFailed] = useState(false)
  useEffect(() => { show(api.opinions(recipeId).catch(() => [])) }, [recipeId, show])

  async function say(memberId: string, verdict: Verdict | null) {
    setFailed(false)
    try { await api.sayHowItWas(recipeId, memberId, verdict); count(verdict); await show(api.opinions(recipeId)) }
    catch { setFailed(true) }
  }

  if (people.length === 0 || (!cooked && people.every((p) => !p.verdict))) return null
  return (
    <Group title="How Was It?" footer="The planner brings back what you’d have again, and leaves out what somebody wouldn’t.">
      {people.map((p) => (
        <div key={p.memberId} className="flex flex-wrap items-center justify-between gap-x-3 gap-y-1 px-4 py-2">
          <span>{p.name}{p.isYou && <span className="text-secondary"> (you)</span>}</span>
          <Verdicts label={`${p.name}’s opinion`} said={p.verdict} onSay={(verdict) => say(p.memberId, verdict)} />
        </div>
      ))}
      <Problem className="px-4 py-3">{failed ? 'That was not saved. Please try again.' : ''}</Problem>
    </Group>
  )
}

/** On a recipe to choose: who would have it again, and who wouldn't. */
export function WhatTheySaid({ recipe }: { recipe: RecipeSummary }) {
  const { again = [], notAgain = [] } = recipe
  return (
    <>
      {again.length > 0 && <span className="block text-footnote text-green">Again: {again.join(', ')}</span>}
      {notAgain.length > 0 && <span className="block text-footnote text-orange">Not again: {notAgain.join(', ')}</span>}
    </>
  )
}
