import { useEffect, useState } from 'react'
import { useNavigate, useSearchParams } from 'react-router'
import { api, HttpError, type OwnPlan as Own, type Plan } from '../api'
import { CheckOwnPlan } from '../CheckOwnPlan'
import { thisWeek, weekRange } from '../dates'
import { Icon } from '../Icon'
import { Spinner } from '../Spinner'
import { NoConnection, Note, Page, Problem } from '../ui'
import { useGeneration } from '../useGeneration'

const EXAMPLE = `Mon tacos
Tue the salmon from example.com/lemon-salmon
Wed leftovers
Thu eating out
We already have the groceries.`

/** For somebody who planned a week themselves: they write it down, check what was understood, and only then it takes the place of the week. */
export default function OwnPlan() {
  const nav = useNavigate()
  const gen = useGeneration()
  const [sp] = useSearchParams()
  const week = sp.get('week') || thisWeek()
  const [loaded, setLoaded] = useState<{ own?: Own; old?: Plan }>()
  const [unreachable, setUnreachable] = useState(false)
  const [tries, setTries] = useState(0)
  const [text, setText] = useState('')
  const [rewriting, setRewriting] = useState(false)
  const [starting, setStarting] = useState(false)
  const [error, setError] = useState('')

  useEffect(() => {
    let ignore = false
    Promise.all([api.ownPlan(week), api.planByWeek(week)]).then(([own, old]) => {
      if (ignore) return
      setLoaded({ own, old }); setUnreachable(false); setText((typed) => typed || own?.text || '')   // what was typed comes back when it could not be read
    }, () => { if (!ignore) setUnreachable(true) })
    return () => { ignore = true }
  }, [week, gen.completedAt, tries])

  async function read() {
    setStarting(true); setError('')
    try {
      await api.readOwnPlan(week, text)
      setRewriting(false)
      setLoaded((now) => ({ ...now, own: undefined }))
      gen.begin('Reading your plan…', () => {})
    } catch (e) {
      const busy = e instanceof HttpError && e.status === 409
      if (busy) gen.begin('Claude is busy with another plan…', () => {})
      setError(busy ? 'Claude was busy with another plan, so this was not sent. Please try again.' : e instanceof HttpError && e.status < 500 ? e.message : 'Your plan was not sent. Please try again.')
    }
    setStarting(false)
  }
  async function cancel() {
    await api.forgetOwnPlan(week).catch(() => {})   // also while it is still being read
    nav(`/?week=${week}`)
  }

  const checking = !!loaded?.own?.preview && !rewriting
  return (
    <Page title={checking ? 'Check Your Plan' : 'Enter Your Own Plan'} subtitle={weekRange(week)}
      actions={<button type="button" onClick={cancel} className="btn px-3 text-tint">Cancel</button>}>
      {unreachable ? <NoConnection onTryAgain={() => setTries((n) => n + 1)}>Your plan can’t be read without one.</NoConnection>
        : !loaded ? <Note>Loading…</Note>
        : checking ? (
          <CheckOwnPlan key={loaded.own!.id} week={week} own={loaded.own!} old={loaded.old} onOldChanged={() => setTries((n) => n + 1)}
            onRewrite={() => setRewriting(true)} onSaved={() => nav(`/?week=${week}`)} />
        ) : (
          <div className="card space-y-4 p-4">
            <label htmlFor="own-plan" className="block">
              <span className="block font-semibold">What did you plan?</span>
              <span className="block text-subhead text-secondary">Write it the way you would tell somebody. Links and whole recipes can go in too. You check everything before the week changes.</span>
            </label>
            <textarea id="own-plan" value={text} onChange={(e) => setText(e.target.value)} rows={12} maxLength={20_000} placeholder={EXAMPLE} disabled={gen.active} className="field" />
            <button type="button" onClick={read} disabled={starting || gen.active || !text.trim()} className="btn w-full bg-tint-fill text-white">
              {starting || gen.active ? <><Spinner />Working…</> : <><Icon name="sparkle" />Read My Plan</>}
            </button>
            <Problem>{error}</Problem>
          </div>
        )}
    </Page>
  )
}
