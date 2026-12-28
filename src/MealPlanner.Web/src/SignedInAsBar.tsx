import { useCallback, useEffect, useState, type ReactNode } from 'react'
import { backToMyAccount } from './api'
import { sessionEvents, somebodyElse, theirName } from './signedInAs'
import { useTitle } from './useTitle'

const clock = (time: number) => new Date(time).toLocaleTimeString(undefined, { hour: 'numeric', minute: '2-digit' })

/** Around every page: says whose account it is while a master admin is signed in as somebody else, and has the way back. */
export function SignedInAsBar({ children }: { children: ReactNode }) {
  const [over, setOver] = useState(() => !!somebodyElse && somebodyElse.ends <= Date.now())
  const [refused, setRefused] = useState('')
  // On a wide screen the tabs are at the top too, and go right below this, however much it says (index.css).
  const measured = useCallback((bar: HTMLElement | null) => {
    if (!bar) return
    const size = new ResizeObserver(() => document.documentElement.style.setProperty('--somebody-else-bar', `${bar.offsetHeight}px`))
    size.observe(bar)
    return () => size.disconnect()
  }, [])

  useEffect(() => {
    if (!somebodyElse) return
    const end = () => setOver(true)
    const refuse = (e: Event) => setRefused((e as CustomEvent<string>).detail)
    const timer = setTimeout(end, somebodyElse.ends - Date.now())
    sessionEvents.addEventListener('over', end)
    sessionEvents.addEventListener('refused', refuse)
    return () => {
      clearTimeout(timer)
      sessionEvents.removeEventListener('over', end)
      sessionEvents.removeEventListener('refused', refuse)
    }
  }, [])

  if (!somebodyElse) return children
  if (over) return <Over />
  return (
    <>
      <aside ref={measured} aria-label="Whose account this is" data-somebody-else className="sticky top-0 z-40 bg-notice pt-[env(safe-area-inset-top)] text-white print:hidden">
        <div className="mx-auto flex max-w-3xl items-center gap-3 px-4 py-2 short:py-1">
          <p className="min-w-0 flex-1 text-subhead">
            <span className="block font-semibold break-words">Signed In as {theirName}</span>
            <span className="block text-footnote">Until {clock(somebodyElse.ends)}. What you change is logged.</span>
          </p>
          <BackToMyAccount className="shrink-0 bg-white px-4 text-subhead text-notice" />
        </div>
        {refused && (
          <p role="alert" className="mx-auto flex max-w-3xl items-center gap-3 px-4 pb-2 text-subhead">
            <span className="flex-1">{refused}</span>
            <button type="button" onClick={() => setRefused('')} className="tap font-semibold underline">OK</button>
          </p>
        )}
      </aside>
      {children}
    </>
  )
}

function BackToMyAccount({ className }: { className: string }) {
  const [busy, setBusy] = useState(false)
  return (
    <button type="button" disabled={busy} onClick={() => { setBusy(true); void backToMyAccount() }} className={`btn ${className}`}>
      {busy ? 'Going Back…' : 'Back to My Account'}
    </button>
  )
}

/** Nothing of their household stays on the screen, and nothing that is done now could end up in the master admin's own. */
function Over() {
  useTitle('No Longer Signed In')
  return (
    <main className="flex min-h-svh items-center justify-center p-5">
      <div className="w-full max-w-sm space-y-6 text-center">
        <div className="space-y-2">
          <h1 className="text-large-title font-bold tracking-tight text-balance short:text-title">No Longer Signed In</h1>
          <p className="text-secondary">
            You were signed in as <span className="font-medium break-words text-label">{theirName}</span>. That ends by itself after an hour.
            What you saved until now is kept. To go on, sign in as them again in Master Admin.
          </p>
        </div>
        <BackToMyAccount className="min-h-13 w-full bg-tint-fill text-white" />
      </div>
    </main>
  )
}
