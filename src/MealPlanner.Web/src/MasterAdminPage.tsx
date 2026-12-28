import type { ReactNode } from 'react'
import { Link } from 'react-router'
import { Icon } from './Icon'
import { Page, Placeholder } from './ui'
import { useAuth } from './useAuth'

/** A page for master admins. The server refuses everybody else too. What is in it is only loaded once that is clear. */
export function MasterAdminPage({ title, subtitle, top = false, children }: { title: string; subtitle?: string; top?: boolean; children: ReactNode }) {
  const { email, isAdmin, loadFailed } = useAuth()
  // The email is there once the account has loaded. When that fails, the page says so above this, with a button to try again.
  if (!email) return <Placeholder title={title}>{loadFailed ? '' : 'Loading…'}</Placeholder>
  if (!isAdmin) return <Placeholder title={title}>You don’t have access to this area.</Placeholder>
  return (
    <Page title={title} subtitle={subtitle}>
      {!top && <Link to="/admin" className="tap inline-flex items-center gap-1 text-tint"><Icon name="left" className="size-4" />Master Admin</Link>}
      {children}
    </Page>
  )
}
