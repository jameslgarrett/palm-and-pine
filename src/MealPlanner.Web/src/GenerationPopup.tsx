import { useEffect, useRef } from 'react'
import { Icon } from './Icon'
import { Spinner } from './Spinner'
import { Sheet } from './ui'

// Stays until it is closed. The reason is in the logs, for whoever runs the app.
export function PlanningFailed({ onClose }: { onClose: () => void }) {
  return (
    <Sheet title="Planning Didn’t Work" onClose={onClose}>
      <div role="alert" className="space-y-3 px-5 pb-5 short:pb-3">
        <p>The planner couldn’t finish. Please try again.</p>
        <p className="text-footnote text-secondary">If it keeps happening, tell the person who runs Palm &amp; Pine for you.</p>
        <button type="button" onClick={onClose} className="btn w-full bg-tint-fill text-white">OK</button>
      </div>
    </Sheet>
  )
}

// Live "Claude is working" popup. Streams progress lines; can be dismissed (work continues in the background).
export function GenerationPopup({ title, lines, onDismiss }: {
  title: string; lines: string[]; onDismiss: () => void
}) {
  const endRef = useRef<HTMLDivElement>(null)
  useEffect(() => { endRef.current?.scrollIntoView({ behavior: 'smooth', block: 'nearest' }) }, [lines])

  const latest = lines[lines.length - 1] ?? 'Getting started…'

  return (
    <Sheet title={<span className="inline-flex items-center gap-2"><Spinner className="size-4 text-secondary" />{title}</span>}
      onClose={onDismiss} closeLabel="Dismiss" closeOnBackdrop={false}>
      <div className="space-y-3 px-5 pb-5 short:pb-3">
        <div>
          <p className="text-title font-semibold short:text-body">{latest}</p>
          <p className="mt-1 text-footnote text-secondary">You can close this. Planning continues in the background.</p>
        </div>
        <div className="card max-h-40 space-y-1.5 overflow-y-auto p-3 short:max-h-28">
          {lines.map((l, i) => {
            const current = i === lines.length - 1
            return (
              <div key={i} className={`flex gap-1.5 text-footnote ${current ? 'font-semibold text-tint' : 'text-secondary'}`}>
                <Icon name={current ? 'right' : 'check'} className="mt-0.5 size-3.5" /><span>{l}</span>
              </div>
            )
          })}
          <div ref={endRef} />
        </div>
        <button type="button" onClick={onDismiss} className="btn w-full bg-fill">Hide</button>
      </div>
    </Sheet>
  )
}
