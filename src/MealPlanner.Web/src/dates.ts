// Weeks run Monday to Sunday and are identified by their Monday as yyyy-mm-dd (local time).
export function mondayOf(d: Date) {
  const x = new Date(d)
  x.setHours(0, 0, 0, 0)
  x.setDate(x.getDate() - ((x.getDay() + 6) % 7))
  return x
}
export function iso(d: Date) {
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`
}
export function addDays(d: Date, n: number) { const x = new Date(d); x.setDate(x.getDate() + n); return x }
export function parseIso(s: string) { return new Date(s + 'T00:00:00') }

const short = (d: Date) => d.toLocaleDateString(undefined, { month: 'short', day: 'numeric' })

/** "Dec 21 – Dec 27" */
export function weekRange(week: string) { const mon = parseIso(week); return `${short(mon)} – ${short(addDays(mon, 6))}` }
/** "Monday, Dec 21" */
export function dayLabel(date: string) { return parseIso(date).toLocaleDateString(undefined, { weekday: 'long', month: 'short', day: 'numeric' }) }
/** "Monday" */
export function dayName(date: string) { return parseIso(date).toLocaleDateString(undefined, { weekday: 'long' }) }
/** "Tue, Jan 5", of a time, on this device's clock. */
export function shortDay(time: string) { return new Date(time).toLocaleDateString(undefined, { weekday: 'short', month: 'short', day: 'numeric' }) }
export function today() { return iso(new Date()) }
export function daysUntil(date: string) { return Math.round((parseIso(date).getTime() - Date.now()) / 86_400_000) }
export function thisWeek() { return iso(mondayOf(new Date())) }
export function nextWeek() { return iso(addDays(mondayOf(new Date()), 7)) }
