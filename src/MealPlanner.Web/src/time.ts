// Format minutes as "45 min" or "1h 30m" (crockpot times read better in hours).
export function fmtMins(m: number): string {
  if (!m || m <= 0) return ''
  if (m < 60) return `${m} min`
  const h = Math.floor(m / 60)
  const r = m % 60
  return r ? `${h}h ${r}m` : `${h}h`
}

/** "18:00:00" as people read it: "6:00 PM". */
export const fmtTime = (time: string) => new Date(`2000-01-01T${time}`).toLocaleTimeString('en-US', { hour: 'numeric', minute: '2-digit' })

// Total wall-clock time = hands-on prep + unattended cook.
export function totalMins(r?: { prepMinutes?: number; cookMinutes?: number } | null): number {
  return (r?.prepMinutes ?? 0) + (r?.cookMinutes ?? 0)
}

export const TIME_OPTIONS = [
  { label: 'Any Time', value: 0 },
  { label: '≤ 20 min', value: 20 },
  { label: '≤ 30 min', value: 30 },
  { label: '≤ 45 min', value: 45 },
]

const NUMBER = String.raw`\d+\s+\d\/\d|\d+\s*[½¼¾]|[½¼¾]|\d\/\d|\d+(?:\.\d+)?`
const TIME = new RegExp(String.raw`(every\s+)?(?<![\d./])(${NUMBER})(?:\s*(?:-|–|—|to|or|and)\s*(?:${NUMBER}))?[\s-]*`
  + String.raw`(?:(hours?|hrs?|h)\b(?:,?\s*(?:and\s+)?(\d+)[\s-]*(?:minutes?|mins?)\b)?|(?:minutes?|mins?)\b)`, 'gi')
const PARTS: Record<string, number> = { '½': 0.5, '¼': 0.25, '¾': 0.75 }
const valueOf = (number: string) => number.split(/\s+|(?=[½¼¾])/)
  .reduce((sum, part) => sum + (PARTS[part] ?? (part.includes('/') ? Number(part[0]) / Number(part[2]) : Number(part))), 0)

/**
 * The minutes a step can be timed for: the ones saved with it, or else each time its text names. For "25 to 30 minutes" that is
 * 25, when it is time to look. "Every 5 minutes" is no time to wait for.
 */
export function timesIn(step: { text: string; timerMinutes?: number | null }): number[] {
  if (step.timerMinutes) return [step.timerMinutes]
  const times = [...step.text.matchAll(TIME)].filter(([, every]) => !every)
    .map(([, , number, hours, more]) => Math.round(valueOf(number) * (hours ? 60 : 1)) + Number(more ?? 0))
  return [...new Set(times)].filter((m) => m >= 1 && m <= 24 * 60)
}
