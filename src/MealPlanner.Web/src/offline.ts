import { HttpError } from './api'

// For a phone without reception. Browsers allow a copy of the app only at an https address and on the computer that runs it.

/** Has sw.js keep a copy of the app, so that it opens without a connection the next time. */
export async function keepApp() {
  if (!('serviceWorker' in navigator)) return
  const startedWithoutIt = !navigator.serviceWorker.controller
  await navigator.serviceWorker.register('/sw.js')
  const { active } = await navigator.serviceWorker.ready
  if (startedWithoutIt) active?.postMessage({ keep: [`${window.location.origin}/`, ...performance.getEntriesByType('resource').map((file) => file.name)] })
}

const PATIENCE_MS = 4_000
const LOST_FOR_MS = 20_000   // one wait is enough for a page that asks several things
let lostAt = 0

/** Whether the server didn't answer. With a tunnel, something answers even when the computer at home is off. */
export const isUnreachable = (e: unknown) => !(e instanceof HttpError) || e.status >= 500

/** For `catch`: there is nothing when the server says no. When it didn't answer, nobody knows, so that stays an error. */
export function ifRefused(e: unknown): undefined {
  if (isUnreachable(e)) throw e
}

/** The server's answer. When that doesn't come, or takes long, it is what this phone kept, if there is any. */
export async function orKept<T>(answer: Promise<T>, kept?: T): Promise<T> {
  if (kept === undefined) return answer
  const patience = Date.now() - lostAt < LOST_FOR_MS ? 0 : PATIENCE_MS
  return new Promise((resolve, reject) => {
    const timer = setTimeout(() => { lostAt = Date.now(); resolve(kept) }, patience)
    answer.then((a) => { lostAt = 0; resolve(a) }, (e) => { if (isUnreachable(e)) resolve(kept); else reject(e) }).finally(() => clearTimeout(timer))
  })
}
