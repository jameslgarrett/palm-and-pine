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
  active: string
  loadFailed: boolean
  refresh: () => Promise<boolean>
  retry: () => Promise<void>
  switchTenant: (subdomain: string) => void
  uploadPhoto: (file: File) => Promise<void>
  signOut: () => void
}

export const AuthContext = createContext<AuthState | null>(null)
export const useAuth = () => useContext(AuthContext)!
