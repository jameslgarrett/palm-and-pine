import { createContext, useContext, useEffect, useState, type ReactNode } from 'react'
import { smallPhoto } from './photoFile'
import { api, getActiveTenant, setActiveTenant as storeActive, type Tenant } from './api'
import { isLoggedIn, rememberPerson, signInEvents, signOut } from './signIn'

type AuthState = {
  authed: boolean
  email?: string
  name?: string
  initials: string
  photo?: string
  isAdmin: boolean
  tenants: Tenant[]
  active: string
  loadFailed: boolean
  refresh: () => Promise<boolean>
  retry: () => Promise<void>
  switchTenant: (subdomain: string) => void
  uploadPhoto: (file: File) => Promise<void>
  signOut: () => void
}

const Ctx = createContext<AuthState | null>(null)
export const useAuth = () => useContext(Ctx)!

function fileToDataUrl(file: Blob) {
  return new Promise<string>((resolve, reject) => {
    const r = new FileReader()
    r.onload = () => resolve(r.result as string)
    r.onerror = reject
    r.readAsDataURL(file)
  })
}

export function AuthProvider({ children }: { children: ReactNode }) {
  const [authed, setAuthed] = useState(isLoggedIn())
  const [email, setEmail] = useState<string>()
  const [name, setName] = useState<string>()
  const [first, setFirst] = useState<string>()
  const [last, setLast] = useState<string>()
  const [photo, setPhoto] = useState<string>()
  const [isAdmin, setIsAdmin] = useState(false)
  const [tenants, setTenants] = useState<Tenant[]>([])
  const [active, setActive] = useState(getActiveTenant())
  const [loadFailed, setLoadFailed] = useState(false)

  /** Loads the account. Answers whether that worked. */
  async function refresh() {
    if (!isLoggedIn()) {
      setAuthed(false); setTenants([]); setEmail(undefined); setPhoto(undefined); setIsAdmin(false); setActive('')
      setName(undefined); setFirst(undefined); setLast(undefined); setLoadFailed(false)
      return false
    }
    setAuthed(true)
    setActive(getActiveTenant())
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
      if (m.email) rememberPerson(m.email) // it can have changed since signing in
      setEmail(m.email ?? undefined)
      setFirst(m.firstName ?? undefined)
      setLast(m.lastName ?? undefined)
      setName([m.firstName, m.lastName].filter(Boolean).join(' ') || undefined)
      // Guard against malformed/truncated data URLs so a bad value falls back to initials (no broken-img console error).
      setPhoto(m.photo && m.photo.startsWith('data:image/') && m.photo.length > 100 ? m.photo : undefined)
      setIsAdmin(m.isAdmin)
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
    signInEvents.addEventListener('ended', ended)
    signInEvents.addEventListener('unreachable', unreachable)
    window.addEventListener('storage', inAnotherTab)
    refresh()
    return () => {
      signInEvents.removeEventListener('ended', ended)
      signInEvents.removeEventListener('unreachable', unreachable)
      window.removeEventListener('storage', inAnotherTab)
    }
  }, [])

  function switchTenant(subdomain: string) {
    storeActive(subdomain)
    setActive(subdomain)
    window.location.reload()
  }

  async function uploadPhoto(file: File) {
    const dataUrl = await fileToDataUrl(await smallPhoto(file, 512)) // it is shown small
    await api.uploadPhoto(dataUrl)
    setPhoto(dataUrl)
  }

  const initials = (((first?.[0] ?? '') + (last?.[0] ?? '')) || (email ?? '?').slice(0, 2)).toUpperCase()

  return (
    <Ctx.Provider value={{ authed, email, name, initials, photo, isAdmin, tenants, active, loadFailed, refresh, retry, switchTenant, uploadPhoto, signOut }}>
      {children}
    </Ctx.Provider>
  )
}
