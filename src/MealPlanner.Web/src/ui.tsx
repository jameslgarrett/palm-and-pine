import { useCallback, useId, useState, type ReactNode } from 'react'
import { Icon } from './Icon'
import ProfileMenu, { AccountNotice } from './pages/ProfileMenu'
import { somebodyElse, theirName } from './signedInAs'
import { useTitle } from './useTitle'

// Shared building blocks, modeled on standard iOS controls. Colors and materials are in index.css.

/** A screen: large title, optional actions, and the account button. */
export function Page({ title, subtitle, actions, children }: { title: string; subtitle?: ReactNode; actions?: ReactNode; children: ReactNode }) {
  useTitle(title)
  return (
    <div className="space-y-5 pt-4 wide:pt-20 short:space-y-3 short:pt-2">
      <header className="flex items-start justify-between gap-3">
        <div className="min-w-0">
          <h1 className="text-large-title short:text-title font-bold tracking-tight text-balance">{title}</h1>
          {subtitle && <p className="text-subhead text-secondary">{subtitle}</p>}
        </div>
        <div className="flex shrink-0 items-center gap-2 print:hidden">
          {actions}
          <ProfileMenu />
        </div>
      </header>
      <AccountNotice />
      {children}
    </div>
  )
}

/** Inset grouped list. `action` is a small button beside the title. */
export function Group({ title, action, footer, children }: { title?: ReactNode; action?: ReactNode; footer?: ReactNode; children: ReactNode }) {
  return (
    <section className="space-y-2">
      {title && (
        <div className="flex items-center justify-between gap-3 px-4">
          <h2 className="text-subhead font-semibold text-secondary">{title}</h2>
          {action}
        </div>
      )}
      <div className="card divide-y divide-line overflow-hidden">{children}</div>
      {footer && <p className="px-4 text-footnote text-secondary">{footer}</p>}
    </section>
  )
}

export function Note({ children }: { children: ReactNode }) {
  return <p className="px-4 py-8 text-center text-secondary">{children}</p>
}

const showNow = (message: HTMLElement | null) => message?.scrollIntoView({ block: 'nearest' })
/** Why something didn't work, next to its button. It comes out from behind the tab bar. Nothing at all while there is nothing to say. */
export function Problem({ className = '', children }: { className?: string; children?: string }) {
  return children ? <p ref={showNow} role="alert" className={`scroll-mb-28 text-subhead text-red ${className}`}>{children}</p> : null
}

/** The server didn't answer. `children` says what that means here. */
export function NoConnection({ onTryAgain, children }: { onTryAgain: () => void; children: ReactNode }) {
  return (
    <div className="card space-y-4 p-6 text-center">
      <div>
        <h2 className="text-title font-bold">No Connection</h2>
        <p className="text-subhead text-secondary">{children}</p>
      </div>
      <button type="button" onClick={onTryAgain} className="btn bg-fill px-5 text-tint">Try Again</button>
    </div>
  )
}

/** A page's loading or "nothing here" state, with its title kept in place. */
export function Placeholder({ title, children }: { title: string; children: ReactNode }) {
  return <Page title={title}><Note>{children}</Note></Page>
}

export function Segmented<T extends string | number>({ label, value, options, onChange, className = '' }: {
  label: string; value: T | null; options: { value: T; label: string; name?: string }[]; onChange: (v: T) => void; className?: string
}) {
  return (
    <div role="group" aria-label={label} className={`inline-flex rounded-full bg-fill p-0.5 ${className}`}>
      {options.map((o) => (
        <button key={o.value} type="button" onClick={() => onChange(o.value)} aria-pressed={o.value === value} aria-label={o.name}
          className={`min-h-11 flex-1 rounded-full px-4 text-subhead whitespace-nowrap ${o.value === value ? 'bg-thumb font-semibold shadow-sm' : 'font-medium'}`}>
          {o.label}
        </button>
      ))}
    </div>
  )
}

export function SearchField({ label, value, onChange, autoFocus }: { label: string; value: string; onChange: (v: string) => void; autoFocus?: boolean }) {
  return (
    <div className="relative">
      <Icon name="search" className="pointer-events-none absolute top-3 left-3 size-5 text-secondary" />
      <input type="search" value={value} onChange={(e) => onChange(e.target.value)} placeholder={label} aria-label={label} autoFocus={autoFocus}
        className="field appearance-none rounded-full pl-10" />
    </div>
  )
}

/** Capsule pop-up menu, on a real select. `active` marks a filter that is in use. */
export function PopUp({ label, value, onChange, active = false, children }: {
  label: string; value: string | number; onChange: (v: string) => void; active?: boolean; children: ReactNode
}) {
  return (
    <span className={`relative inline-flex rounded-full bg-fill ${active ? 'text-tint' : ''}`}>
      <select aria-label={label} value={value} onChange={(e) => onChange(e.target.value)}
        className="min-h-11 max-w-56 field-sizing-content appearance-none rounded-full bg-transparent pr-8 pl-4 text-subhead font-medium">
        {children}
      </select>
      <Icon name="upDown" className="pointer-events-none absolute top-3.5 right-2.5 size-4 opacity-70" />
    </span>
  )
}

/** On/off capsule for filters and choices. */
export function Chip({ on, onClick, children }: { on: boolean; onClick: () => void; children: ReactNode }) {
  return (
    <button type="button" onClick={onClick} aria-pressed={on}
      className={`inline-flex min-h-11 items-center gap-1.5 rounded-full px-4 text-subhead font-medium ${on ? 'bg-tint-fill text-white' : 'bg-fill'}`}>
      {children}
    </button>
  )
}

/**
 * Sheet from the bottom on phones, centered on larger and on short screens. It is the browser's own dialog: nothing behind it can be
 * reached by Tab or a screen reader, and when it closes, the button that opened it has the focus again.
 */
export function Sheet({ title, onClose, closeLabel = 'Close', closeOnBackdrop = true, children }: {
  title: ReactNode; onClose: () => void; closeLabel?: string; closeOnBackdrop?: boolean; children: ReactNode
}) {
  const [open, setOpen] = useState(false)
  const titleId = useId()
  const show = useCallback((dialog: HTMLDialogElement) => {
    dialog.showModal()
    setOpen(true)   // the content comes after that, because `autoFocus` works only on what can be seen
    return () => dialog.close()
  }, [])

  return (
    <dialog ref={show} aria-labelledby={titleId}
      onClick={(e) => { e.stopPropagation(); if (closeOnBackdrop && e.target === e.currentTarget) onClose() }}
      onCancel={(e) => { e.preventDefault(); onClose() }}   // Android's Back
      onKeyDown={(e) => { if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); onClose() } }}
      className="fixed inset-0 m-0 h-full max-h-none w-full max-w-none items-end justify-center bg-black/40 text-label backdrop:bg-transparent open:flex sm:items-center sm:p-4 short:items-center short:p-2 print:hidden">
      <div className="raised flex max-h-[90svh] w-full max-w-lg flex-col overflow-hidden rounded-t-[2rem] bg-canvas shadow-2xl sm:rounded-[2rem] short:overflow-y-auto short:rounded-[1.75rem]">
        {somebodyElse && <p className="bg-notice px-5 py-1.5 text-footnote font-semibold break-words text-white">Signed In as {theirName}</p>}   {/* the bar is behind this */}
        <div className="flex items-center justify-between gap-3 bg-canvas py-3 pr-3 pl-5 short:sticky short:top-0 short:z-10 short:py-1.5">
          <h2 id={titleId} className="min-w-0 font-semibold break-words">{title}</h2>
          <button type="button" onClick={onClose} aria-label={closeLabel} className="icon-btn bg-fill"><Icon name="x" /></button>
        </div>
        {open && children}
      </div>
    </dialog>
  )
}
