import { createContext, useContext, useEffect, useRef, useState, type ReactNode } from 'react'
import { api } from './api'
import { GenerationPopup } from './GenerationPopup'
import { Spinner } from './Spinner'

// App-wide "Claude is working" state. A single household job runs at a time (enforced server-side).
// The popup re-shows on every page load / refresh while a job runs, so it can never be lost.
type GenState = {
  active: boolean
  title: string
  progress: string[]
  completedAt: number          // bumps each time a job finishes — pages watch this to reload
  begin: (title: string) => void
}
const Ctx = createContext<GenState | null>(null)
export const useGeneration = () => useContext(Ctx)!

export function GenerationProvider({ children }: { children: ReactNode }) {
  const [active, setActive] = useState(false)
  const [title, setTitle] = useState('Working…')
  const [progress, setProgress] = useState<string[]>([])
  const [open, setOpen] = useState(true)
  const [completedAt, setCompletedAt] = useState(0)
  const pollRef = useRef<number | null>(null)

  function stopPoll() { if (pollRef.current) { clearInterval(pollRef.current); pollRef.current = null } }
  function startPoll() {
    if (pollRef.current) return
    pollRef.current = window.setInterval(async () => {
      const s = await api.generationStatus().catch(() => null)
      if (!s) return
      setProgress(s.progress ?? [])
      if (!s.generating) { setActive(false); setOpen(true); stopPoll(); setCompletedAt(Date.now()) }
    }, 1200)
  }

  // On load (incl. refresh), detect a job already running so progress keeps showing.
  useEffect(() => {
    let cancelled = false
    api.generationStatus().then((s) => {
      if (cancelled || !s.generating) return
      setActive(true); setOpen(true); setProgress(s.progress ?? []); startPoll()
    }).catch(() => {})
    return () => { cancelled = true; stopPoll() }
  }, [])

  function begin(t: string) { setTitle(t); setProgress([]); setActive(true); setOpen(true); startPoll() }

  return (
    <Ctx.Provider value={{ active, title, progress, completedAt, begin }}>
      {children}
      {active && open && <GenerationPopup title={title} lines={progress} onDismiss={() => setOpen(false)} />}
      {active && !open && (
        <button onClick={() => setOpen(true)}
          className="btn glass fixed right-4 bottom-24 z-30 text-subhead wide:bottom-6 short:bottom-3 print:hidden">
          <Spinner className="size-4 text-tint" /> Working… Tap to View
        </button>
      )}
    </Ctx.Provider>
  )
}
