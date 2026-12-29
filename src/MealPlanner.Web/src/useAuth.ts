import { createContext, useContext } from 'react'
import type { Tenant } from './api'

type AuthState = {
  authed: boolean
  email?: string
  name?: string
  initials: string
  photo?: string
  isAdmin: boolean
  tenants: Tenant[]
  outOfUse: string[]   // the names of this person's households that a master admin took out of use
  active: string
  loadFailed: boolean
  refresh: () => Promise<boolean>
  retry: () => Promise<void>
  switchTenant: (subdomain: string) => void
  savePhoto: (file: File | null) => Promise<void>   // null takes it away
  signOut: () => void
}

export const AuthContext = createContext<AuthState | null>(null)
export const useAuth = () => useContext(AuthContext)!
