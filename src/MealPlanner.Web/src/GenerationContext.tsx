import { useEffect, useRef, useState, type ReactNode } from 'react'
import { did } from './analytics'
import { api, getActiveTenant } from './api'
import { GenerationPopup, PlanningFailed } from './GenerationPopup'
import { Spinner } from './Spinner'
import { GenerationContext } from './useGeneration'

// The household this browser is waiting for. A phone may drop the page while Claude works, and then has to say afterwards
// how it went. Others in the household didn't ask for anything, so they aren't told.
const WAITING = 'waitingForPlan'
const NEW_WEEK = 'waitingForNewWeek'   // and not for a change to one: only a new week is counted

export function GenerationProvider({ children }: { children: ReactNode }) {
  const [active, setActive] = useState(false)
  const [title, setTitle] = useState('Working…')
  const [progress, setProgress] = useState<string[]>([])
  const [open, setOpen] = useState(true)
  const [completedAt, setCompletedAt] = useState(0)
  const [failed, setFailed] = useState(false)
  const pollRef = useRef<number | null>(null)
  const giveBackRef = useRef<(() => void) | null>(null)

  function stopPoll() { if (pollRef.current) { clearInterval(pollRef.current); pollRef.current = null } }
  function end(didFail: boolean) {
    setFailed(didFail)
    if (didFail) giveBackRef.current?.()
    else {
      if (localStorage.getItem(NEW_WEEK)) did('week planned', 'claude')
      localStorage.removeItem(WAITING)
    }
    localStorage.removeItem(NEW_WEEK)
    giveBackRef.current = null
  }
  function closeFailed() { setFailed(false); localStorage.removeItem(WAITING) }
  function follow() {
    localStorage.setItem(WAITING, getActiveTenant())
    setFailed(false); setActive(true); setOpen(true); startPoll()
  }
  function startPoll() {
    if (pollRef.current) return
    pollRef.current = window.setInterval(async () => {
      const s = await api.generationStatus().catch(() => null)
      if (!s) return
      setProgress(s.progress ?? [])
      if (!s.generating) { setActive(false); setOpen(true); stopPoll(); end(s.failed); setCompletedAt(Date.now()) }
    }, 1200)
  }

  // On load (incl. refresh), detect a job already running so progress keeps showing, or say that it failed meanwhile.
  useEffect(() => {
    let cancelled = false
    api.generationStatus().then((s) => {
      if (cancelled) return
      if (s.generating) { setProgress(s.progress ?? []); follow() }
      else if (localStorage.getItem(WAITING) === getActiveTenant()) end(s.failed)
    }).catch(() => {})
    return () => { cancelled = true; stopPoll() }
  }, [])

  function begin(t: string, giveBack: () => void, newWeek = false) {
    if (newWeek) localStorage.setItem(NEW_WEEK, 'true')
    else localStorage.removeItem(NEW_WEEK)
    giveBackRef.current = giveBack; setTitle(t); setProgress([]); follow()
  }

  return (
    <GenerationContext.Provider value={{ active, title, progress, completedAt, begin }}>
      {children}
      {active && open && <GenerationPopup title={title} lines={progress} onDismiss={() => setOpen(false)} />}
      {failed && <PlanningFailed onClose={closeFailed} />}
      {active && !open && (
        <button onClick={() => setOpen(true)}
          className="btn glass fixed right-4 bottom-24 z-30 text-subhead wide:bottom-6 short:bottom-3 print:hidden">
          <Spinner className="size-4 text-tint" /> Working… Tap to View
        </button>
      )}
    </GenerationContext.Provider>
  )
}
