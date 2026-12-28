import { useState } from 'react'
import { Link, useLocation } from 'react-router'
import { useAuth } from '../useAuth'
import { Icon } from '../Icon'
import { keptLists } from '../keptGroceries'
import { SignOutButton } from '../SignOutButton'

const row = 'flex min-h-11 w-full items-center justify-between gap-3 px-4 py-2 text-left hover:bg-fill'

/** Photo or initials, like a contact picture. */
export function Avatar({ photo, initials, className = 'size-9 text-footnote' }: { photo?: string; initials: string; className?: string }) {
  return (
    <span aria-hidden className={`flex shrink-0 items-center justify-center overflow-hidden rounded-full bg-gradient-to-b from-[#8e95a3] to-[#636975] font-semibold text-white ${className}`}>
      {photo ? <img src={photo} alt="" className="h-full w-full object-cover" /> : initials}
    </span>
  )
}

/** Shown while the account could not be loaded. The person is still signed in. */
export function AccountNotice() {
  const { loadFailed, retry } = useAuth()
  const [busy, setBusy] = useState(false)
  const { pathname } = useLocation()
  if (!loadFailed) return null
  const hasList = keptLists().length > 0
  if (hasList && pathname === '/groceries') return null   // it works, and says itself that there is no connection

  async function tryAgain() {
    setBusy(true)
    try { await retry() } finally { setBusy(false) }
  }

  return (
    <div role="alert" className="card flex items-center justify-between gap-3 p-4 print:hidden">
      <p className="text-subhead"><span className="block font-semibold">Couldn’t Load Your Account</span>You are still signed in.
        {hasList && <> Your <Link to="/groceries" className="link">grocery list</Link> is on this device.</>}</p>
      <button type="button" onClick={tryAgain} disabled={busy} className="btn shrink-0 bg-fill px-4 text-tint">{busy ? 'Trying…' : 'Try Again'}</button>
    </div>
  )
}

export default function ProfileMenu() {
  const auth = useAuth()
  const [open, setOpen] = useState(false)
  const close = () => setOpen(false)

  return (
    <div className="relative print:hidden" onKeyDown={(e) => { if (e.key === 'Escape') close() }}>
      <button type="button" onClick={() => setOpen((o) => !o)} title={auth.email} aria-label={auth.photo ? 'Account menu' : `${auth.initials} Account menu`} aria-expanded={open} className="icon-btn">
        <Avatar photo={auth.photo} initials={auth.initials} />
      </button>

      {open && (
        <>
          <div className="fixed inset-0 z-30" onClick={close} />
          <div className="raised absolute right-0 z-30 mt-1 max-h-[75svh] w-64 divide-y divide-line overflow-y-auto rounded-3xl bg-card shadow-2xl ring-1 ring-line">
            <div className="px-4 py-3">
              {auth.name && <div className="truncate font-semibold">{auth.name}</div>}
              <div className="truncate text-footnote text-secondary">{auth.email}</div>
            </div>
            <Link to="/me" onClick={close} className={row}>Your Profile</Link>
            <Link to="/settings" onClick={close} className={row}>Household Settings</Link>
            {auth.isAdmin && <Link to="/admin" onClick={close} className={row}>Master Admin</Link>}
            <div>
              <div className="px-4 pt-3 pb-1 text-footnote font-semibold text-secondary">Switch Household</div>
              {auth.tenants.map((t) => (
                <button key={t.id} type="button" onClick={() => auth.switchTenant(t.subdomain)} aria-pressed={t.subdomain === auth.active} className={row}>
                  {t.name}{t.subdomain === auth.active && <Icon name="check" className="size-5 text-tint" />}
                </button>
              ))}
            </div>
            <SignOutButton className={`${row} text-red`} />
          </div>
        </>
      )}
    </div>
  )
}
