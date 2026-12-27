// While something on a page has two versions, to find out which works better, this says which one somebody sees. flags/flagd.json has
// the shares, and experiments in Tracked.cs the questions. Once it is decided, delete the version that lost, and the flag.
import { useEffect, useEffectEvent, useState } from 'react'
import { countsVisits, isLeftOut, visitor } from './analytics'

type Flag = 'empty-week'
type Version = 'A' | 'B'
type Versions = Partial<Record<Flag, Version>>

/** Asked once and then remembered, so a page never changes while somebody is using the app. */
let asked: { by: string; answer: Promise<Versions> } | undefined

function versionsFor(by: string) {
  if (asked?.by !== by) asked = { by, answer: ask(by).catch(() => ({})) }
  return asked.answer
}

async function ask(by: string): Promise<Versions> {
  const res = await fetch('/api/versions', {
    method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ visitor: by }), signal: AbortSignal.timeout(1500),
  })
  return res.ok ? res.json() : {}
}

/**
 * Nothing until it is known, so nobody sees A turn into B. A is how it was before: for everybody who isn't counted, and when the
 * server can't say. Only who really takes part is counted, by `seen`.
 */
export function useVersion(flag: Flag, seen: (version: Version) => void): Version | undefined {
  const [version, setVersion] = useState<Version | undefined>(() => (countsVisits && !isLeftOut() ? undefined : 'A'))
  const count = useEffectEvent(seen)
  useEffect(() => {
    if (!countsVisits || isLeftOut()) return
    let here = true
    versionsFor(visitor()).then((all) => {
      if (!here) return
      setVersion(all[flag] ?? 'A')
      if (all[flag]) count(all[flag])
    })
    return () => { here = false }
  }, [flag])
  return version
}
