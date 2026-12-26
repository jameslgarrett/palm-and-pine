import type { BarShelf, DrinkKind } from './api'

// The names people see for the shelves of the home bar and the kinds of drink. The server keeps the short ones.

export const SHELVES: { shelf: BarShelf; label: string }[] = [
  { shelf: 'Spirits', label: 'Spirits' },
  { shelf: 'Liqueurs', label: 'Liqueurs & Vermouth' },
  { shelf: 'Wine', label: 'Wine' },
  { shelf: 'Beer', label: 'Beer & Cider' },
  { shelf: 'Mixers', label: 'Mixers' },
  { shelf: 'Garnishes', label: 'Fruit & Garnishes' },
  { shelf: 'Other', label: 'Other' },
]

export const KINDS: Record<DrinkKind, string> = { Wine: 'Wine', Beer: 'Beer', Cocktail: 'Cocktail', AlcoholFree: 'Alcohol-Free' }

/** "Alex", "Alex and Robin", "Alex, Robin and Sam". */
export const listed = (names: string[]) =>
  names.length <= 1 ? names.join('') : `${names.slice(0, -1).join(', ')} and ${names[names.length - 1]}`
