import { createContext, useContext, useEffect, useRef, useState, type ReactNode } from 'react'
import { api, getActiveTenant } from './api'
import { GenerationPopup, PlanningFailed } from './GenerationPopup'
import { Spinner } from './Spinner'

// App-wide "Claude is working" state. A single household job runs at a time (enforced server-side).
// The popup re-shows on every page load / refresh while a job runs, so it can never be lost.
type GenState = {
  active: boolean
  title: string
  progress: string[]
  completedAt: number          // bumps each time a job finishes — pages watch this to reload
  begin: (title: string, giveBack: () => void) => void   // giveBack puts what was typed back, to try again after a failure
}
const Ctx = createContext<GenState | null>(null)
export const useGeneration = () => useContext(Ctx)!

// The household this browser is waiting for. A phone may drop the page while Claude works, and then has to say afterwards
// how it went. Others in the household didn't ask for anything, so they aren't told.
const WAITING = 'waitingForPlan'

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
    else localStorage.removeItem(WAITING)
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

  function begin(t: string, giveBack: () => void) { giveBackRef.current = giveBack; setTitle(t); setProgress([]); follow() }

  return (
    <Ctx.Provider value={{ active, title, progress, completedAt, begin }}>
      {children}
      {active && open && <GenerationPopup title={title} lines={progress} onDismiss={() => setOpen(false)} />}
      {failed && <PlanningFailed onClose={closeFailed} />}
      {active && !open && (
        <button onClick={() => setOpen(true)}
          className="btn glass fixed right-4 bottom-24 z-30 text-subhead wide:bottom-6 short:bottom-3 print:hidden">
          <Spinner className="size-4 text-tint" /> Working… Tap to View
        </button>
      )}
    </Ctx.Provider>
  )
}
