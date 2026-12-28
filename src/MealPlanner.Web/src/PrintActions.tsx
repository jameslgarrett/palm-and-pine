import { useState } from 'react'
import { Icon } from './Icon'
import { somebodyElse } from './signedInAs'
import { Spinner } from './Spinner'

// Print + PDF actions for document-like views (meal plan, menu, grocery list, recipe).
// Print opens a standalone view in a new window/tab which auto-fires the system print dialog.
// PDF downloads a server-rendered file. Hidden from the printed output itself via `print:hidden`.
export function PrintActions({ printPath, onPdf, label, className = 'bg-fill text-tint' }: {
  printPath: string; onPdf: () => Promise<void>; label: string; className?: string
}) {
  const [busy, setBusy] = useState(false)

  async function pdf() {
    if (busy) return
    setBusy(true)
    try { await onPdf() }
    catch (e) { console.error('PDF download failed', e); alert('Sorry — the PDF could not be generated.') }
    finally { setBusy(false) }
  }

  // With `noopener` the new tab wouldn't know that this one is signed in as somebody else.
  const print = () => window.open(printPath, '_blank', somebodyElse ? '' : 'noopener')

  return (
    <span className="inline-flex items-center gap-2 print:hidden">
      <button type="button" onClick={print} className={`icon-btn ${className}`}
        aria-label={`Print ${label}`} title={`Print ${label}`}><Icon name="printer" /></button>
      <button type="button" onClick={pdf} disabled={busy} className={`icon-btn ${className}`}
        aria-label={`Download PDF of ${label}`} title={`Download PDF of ${label}`}>{busy ? <Spinner /> : <Icon name="pdf" />}</button>
    </span>
  )
}
