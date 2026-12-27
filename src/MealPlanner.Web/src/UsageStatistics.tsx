import { useState } from 'react'
import { browserAsksNotTo, countsVisits, isLeftOut, leaveOut } from './analytics'
import { Group } from './ui'

/** Only there when whoever runs the app counts how it is used. */
export function UsageStatistics() {
  const [counted, setCounted] = useState(!isLeftOut())
  if (!countsVisits) return null
  const asked = browserAsksNotTo()
  return (
    <Group title="Usage Statistics" footer="Which pages are opened, and whether a planned dinner gets shopped for, cooked and rated. Never who you are, what a recipe is called or what you eat. The numbers stay with whoever runs this app.">
      <label className="flex min-h-13 items-center gap-3 px-4 py-2">
        <input type="checkbox" checked={counted} disabled={asked} onChange={(e) => { leaveOut(!e.target.checked); setCounted(e.target.checked) }} className="check" />
        <span className="min-w-0 flex-1">
          <span className="block">Count Me on This Device</span>
          {asked && <span className="block text-footnote text-secondary">This browser asks not to be followed, so nothing is counted.</span>}
        </span>
      </label>
    </Group>
  )
}
