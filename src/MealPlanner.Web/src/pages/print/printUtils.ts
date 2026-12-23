import { useEffect, useRef } from 'react'
import { addDays, iso, parseIso } from '../../dates'

export const DOW = ['Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday']

// The seven dates of a plan week (weekStart is the Monday).
export function weekDates(weekStart: string): string[] {
  return Array.from({ length: 7 }, (_, i) => iso(addDays(parseIso(weekStart), i)))
}

// Open the system print dialog once the page's data is ready. Guarded against
// React StrictMode's double-effect so it only fires a single time.
export function useAutoPrint(ready: boolean) {
  const fired = useRef(false)
  useEffect(() => {
    if (!ready || fired.current) return
    fired.current = true
    const t = setTimeout(() => window.print(), 350)
    return () => clearTimeout(t)
  }, [ready])
}
