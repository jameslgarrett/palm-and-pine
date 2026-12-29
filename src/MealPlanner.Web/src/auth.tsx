import { useEffect, useRef, useState, type ReactNode } from 'react'
import { profilePhoto, shownPhoto } from './photoFile'
import { api, getActiveTenant, setActiveTenant as storeActive, type Tenant } from './api'
import { leaveTo, somebodyElse } from './signedInAs'
import { isLoggedIn, rememberPerson, signInEvents, signOut } from './signIn'
import { AuthContext } from './useAuth'

export function AuthProvider({ children }: { children: ReactNode }) {
  const [authed, setAuthed] = useState(isLoggedIn())
  const [email, setEmail] = useState<string>()
  const [name, setName] = useState<string>()
  const [first, setFirst] = useState<string>()
  const [last, setLast] = useState<string>()
  const [photo, setPhoto] = useState<string>()
  const [isAdmin, setIsAdmin] = useState(false)
  const [tenants, setTenants] = useState<Tenant[]>([])
  const [outOfUse, setOutOfUse] = useState<string[]>([])
  const [active, setActive] = useState(getActiveTenant())
  const [loadFailed, setLoadFailed] = useState(false)
  const changes = useRef(0)   // of their own account, here. An answer from before one must not undo it.

  /** Goes by the sign-in as it is now, and loads the account. Answers whether that worked. */
  async function refresh() {
    changes.current++
    if (!isLoggedIn()) {
      if (somebodyElse) leaveTo('/')   // signed out in another tab
      setAuthed(false); setTenants([]); setEmail(undefined); setPhoto(undefined); setIsAdmin(false); setActive(''); setOutOfUse([])
      setName(undefined); setFirst(undefined); setLast(undefined); setLoadFailed(false)
      return false
    }
    setAuthed(true)
    setActive(getActiveTenant())
    return load()
  }

  async function load() {
    try {
      const t = await api.myTenants()
      if (!isLoggedIn()) return false // signed out while this loaded, so there is nothing to remember
      // A notification can be about the household that isn't open.
      const about = new URLSearchParams(window.location.search).get('household')
      if (about && about !== getActiveTenant() && t.some((x) => x.subdomain === about)) { switchTenant(about); return false }
      setTenants(t)
      if (!getActiveTenant() && t.length) {
        storeActive(t[0].subdomain)
        setActive(t[0].subdomain)
      }
      const m = await api.me()
      if (!isLoggedIn()) return false
      show(m)
      setOutOfUse(m.outOfUse)
      setLoadFailed(false)
      return true
    } catch {
      // Only a refused sign-in ends it (see send() in api.ts). Anything else, such as a server that is restarting or a
      // page that is left while it loads, says nothing about the sign-in. Until a household has been remembered, the
      // server uses the first one by name, which is also the one remembered above.
      if (isLoggedIn()) setLoadFailed(true)
      return false
    }
  }

  function show(m: Awaited<ReturnType<typeof api.me>>) {
    if (m.email && !somebodyElse) rememberPerson(m.email) // it can have changed since signing in
    setEmail(m.email ?? undefined)
    setFirst(m.firstName ?? undefined)
    setLast(m.lastName ?? undefined)
    setName([m.firstName, m.lastName].filter(Boolean).join(' ') || undefined)
    setPhoto(shownPhoto(m.photo))
    setIsAdmin(m.isAdmin)
  }

  async function retry() {
    // The page on screen has probably missed its own data too, so load that again as well.
    if (await refresh()) window.location.reload()
  }

  useEffect(() => {
    // The sign-in can also end while a page is open, here or in another tab.
    const ended = () => { refresh() }
    const unreachable = () => setLoadFailed(true)
    const inAnotherTab = (e: StorageEvent) => {
      if (e.key !== 'token' && e.key !== null) return
      if (!isLoggedIn()) refresh()
      else if (!e.oldValue) window.location.reload() // signed in, maybe as someone else
    }
    // A phone keeps the app open for days, and a master admin can have changed the name or the photo meanwhile.
    const back = () => {
      if (document.visibilityState !== 'visible' || !isLoggedIn()) return
      const before = changes.current
      api.me().then((m) => { if (isLoggedIn() && changes.current === before) show(m) }).catch(() => {})
    }
    signInEvents.addEventListener('ended', ended)
    signInEvents.addEventListener('unreachable', unreachable)
    window.addEventListener('storage', inAnotherTab)
    document.addEventListener('visibilitychange', back)
    if (isLoggedIn()) load()   // otherwise there is nothing to load
    return () => {
      signInEvents.removeEventListener('ended', ended)
      signInEvents.removeEventListener('unreachable', unreachable)
      window.removeEventListener('storage', inAnotherTab)
      document.removeEventListener('visibilitychange', back)
    }
  }, [])

  function switchTenant(subdomain: string) {
    storeActive(subdomain)
    setActive(subdomain)
    window.location.reload()
  }

  async function savePhoto(file: File | null) {
    const photo = file && await profilePhoto(file)
    await api.savePhoto(photo)
    changes.current++
    setPhoto(photo ?? undefined)
  }

  const initials = (((first?.[0] ?? '') + (last?.[0] ?? '')) || (email ?? '?').slice(0, 2)).toUpperCase()

  return (
    <AuthContext.Provider value={{ authed, email, name, initials, photo, isAdmin, tenants, outOfUse, active, loadFailed, refresh, retry, switchTenant, savePhoto, signOut }}>
      {children}
    </AuthContext.Provider>
  )
}
