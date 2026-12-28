import { useEffect } from 'react'
import { Outlet, useLocation, useMatches } from 'react-router'
import { opened } from './analytics'
import { SignedInAsBar } from './SignedInAsBar'
import { useAuth } from './useAuth'

/** Around every page, to count which ones are opened, and to say whose account it is when that is somebody else's. */
export default function Visits() {
  const { authed } = useAuth()
  const { key } = useLocation()
  const matches = useMatches()
  const { pathname, params } = matches[matches.length - 1]
  const asksToSignIn = !authed && matches.some((m) => m.id === 'app')
  const page = asksToSignIn ? '/sign-in' : withoutIds(pathname, params)
  useEffect(() => opened(page, key), [page, key])
  return <SignedInAsBar><Outlet /></SignedInAsBar>
}

/** `/cook/:id`, as in main.tsx: which recipe it was is nobody's business. */
function withoutIds(path: string, params: Record<string, string | undefined>) {
  for (const [name, value] of Object.entries(params)) if (value) path = path.replace(value, `:${name}`)
  return path.length > 1 ? path.replace(/\/$/, '') : path
}
