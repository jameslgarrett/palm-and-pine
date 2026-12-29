// A master admin can use the app as somebody else for a while, to help them. That is only so in the tab where it started: the master
// admin's own sign-in stays as it is, and each request of this tab also says which session it belongs to. The server looks that up
// every time (SignedInAs.cs), so nothing here can make it last longer. It starts and ends by loading the page anew.

type SomebodyElse = {
  session: string; email: string; name: string
  ends: number    // by this device's clock
  from: string    // the page to go back to
}

const KEY = 'somebodyElse'

/** In a request: the session. In an answer: that it is over. */
export const SESSION_HEADER = 'X-Signed-In-As'

/** `over`: the server doesn't accept the session any more. `refused`: only the owner can do this, in the server's words. */
export const sessionEvents = new EventTarget()

function read(): SomebodyElse | null {
  try { return JSON.parse(sessionStorage.getItem(KEY) ?? 'null') } catch { return null }
}

/** Who this tab is signed in as, when that isn't the person who signed in. */
export const somebodyElse = read()
export const theirName = somebodyElse ? somebodyElse.name || somebodyElse.email : ''

/** For what belongs to a person: which household is open, their grocery lists. It must not get mixed up with the master admin's own. */
export const personal = somebodyElse ? sessionStorage : localStorage

export function startAs(who: Omit<SomebodyElse, 'ends' | 'from'> & { expiresIn: number }, household: string) {
  sessionStorage.clear()   // the only other thing there is what the master admin corrected in a plan of their own and didn’t save (CheckOwnPlan.tsx)
  const { session, email, name, expiresIn } = who
  sessionStorage.setItem(KEY, JSON.stringify({ session, email, name, ends: Date.now() + expiresIn * 1000, from: window.location.pathname } satisfies SomebodyElse))
  sessionStorage.setItem('activeTenant', household)
  window.location.assign('/')
}

/** Forgets the session, here only. From the next page on, this tab is the master admin's own again. */
export function leaveTo(page: string) {
  sessionStorage.clear()
  window.location.replace(page)
}
