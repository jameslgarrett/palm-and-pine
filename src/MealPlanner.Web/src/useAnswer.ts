import { useCallback, useRef, useState } from 'react'

/**
 * What the server says, for a page that also changes it. Answers can come in another order than they were asked for, and one
 * from before a change would undo it on screen. So `show` leaves out an answer when one that was asked for later is there already.
 */
export function useAnswer<T>(first: T) {
  const [answer, setAnswer] = useState(first)
  const asked = useRef(0)
  const shown = useRef(0)
  const show = useCallback(async (coming: Promise<T>) => {
    const mine = ++asked.current
    const now = await coming
    if (mine < shown.current) return
    shown.current = mine
    setAnswer(() => now)
  }, [])
  return [answer, show] as const
}
