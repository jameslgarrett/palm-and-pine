// Format minutes as "45 min" or "1h 30m" (crockpot times read better in hours).
export function fmtMins(m: number): string {
  if (!m || m <= 0) return ''
  if (m < 60) return `${m} min`
  const h = Math.floor(m / 60)
  const r = m % 60
  return r ? `${h}h ${r}m` : `${h}h`
}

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
