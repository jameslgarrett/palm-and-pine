const DOLLARS = new Intl.NumberFormat('en-US', { style: 'currency', currency: 'USD' })
const ROUND = new Intl.NumberFormat('en-US', { style: 'currency', currency: 'USD', maximumFractionDigits: 0 })

/** "$1,284.50" */
export const dollars = (amount: number) => DOLLARS.format(amount)
/** "$1,285" */
export const roundDollars = (amount: number) => ROUND.format(amount)

/** What somebody typed: "84.20", "$1,284.50" or "84,20". Nothing when it is no amount. */
export function readAmount(typed: string): number | undefined {
  const text = typed.replace(/[$\s]/g, '')
  const plain = /^\d+,\d{1,2}$/.test(text) ? text.replace(',', '.') : text.replace(/,(?=\d{3}(\D|$))/g, '')
  return /^(\d+\.?\d{0,2}|\.\d{1,2})$/.test(plain) && Number(plain) > 0 ? Number(plain) : undefined
}
