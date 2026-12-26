// Scale the quantities of a free-form amount string ("2 cups", "1 1/2 lb", "2-3 sprigs", "2 cups (480 ml)") by a factor.
// Display-only helper for Cook Mode's servings scaler. Leaves the unit/text intact; no-ops if it can't parse.
const QTY = String.raw`(?:\d+\s+\d+\/\d+|\d+\/\d+|\d+(?:\.\d+)?)`
const LEAD = new RegExp(String.raw`^\s*${QTY}(?:\s*(?:-|–|to|or)\s*${QTY})?`, 'i')
const PACK = /^\s*(?:can|tin|jar|bottle|container|package|packet|pack|pkg|bag|box)/i
// The same amount again in other units, "(480 ml)", or a second part of it, "plus 1 tablespoon".
const MORE = /\((?:about |approx\.? |~ ?)?\d[^)]*\)|(?:\bplus\b|\+)\s*\d.*/gi

function toNumber(q: string): number {
  q = q.trim()
  if (q.includes('/')) {
    const parts = q.split(/\s+/)
    const frac = parts[parts.length - 1].split('/')
    const whole = parts.length === 2 ? parseFloat(parts[0]) : 0
    return whole + parseFloat(frac[0]) / parseFloat(frac[1])
  }
  return parseFloat(q)
}

/** A number of times, as in "1½×". Meals are cooked in halves. */
export function timesLabel(times: number): string {
  return `${times < 1 ? '' : Math.floor(times)}${times % 1 ? '½' : ''}×`
}

const FRACTIONS: [number, string][] = [[0, ''], [0.25, '1/4'], [0.33, '1/3'], [0.5, '1/2'], [0.67, '2/3'], [0.75, '3/4']]

function fmt(v: number): string {
  if (v <= 0) return '0'
  const whole = Math.floor(v)
  let rem = v - whole
  // snap remainder to the nearest common fraction
  let best = FRACTIONS[0], bestD = Infinity
  for (const f of FRACTIONS) { const d = Math.abs(rem - f[0]); if (d < bestD) { bestD = d; best = f } }
  if (best[0] === 0 || bestD > 0.08) {
    // not close to a nice fraction → decimal (or just the rounded whole)
    if (Math.abs(rem) < 0.08 && whole > 0) return String(whole)
    return v.toFixed(2).replace(/\.?0+$/, '')
  }
  rem = best[0]
  if (best[0] >= 0.95) return String(whole + 1)
  return whole > 0 ? `${whole} ${best[1]}` : best[1]
}

export function scaleAmount(amount: string | null | undefined, factor: number): string {
  if (!amount) return ''
  if (factor === 1) return amount
  const lead = amount.match(LEAD)?.[0]
  if (!lead) return amount
  const scale = (text: string) => text.replace(new RegExp(QTY, 'g'), (q) => fmt(toNumber(q) * factor))
  const rest = amount.slice(lead.length)
  // In "1 (14-ounce) can" and "2 cans (14 oz)" the brackets hold the size of one, which stays the same.
  const isSize = /^\s*\(/.test(rest) || PACK.test(rest)
  return scale(lead) + (isSize ? rest : rest.replace(MORE, scale))
}
