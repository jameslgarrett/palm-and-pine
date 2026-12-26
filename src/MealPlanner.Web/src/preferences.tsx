import type { Drinks, Preferences } from './api'
import { csv } from './words'

// What somebody eats: three lists of words, typed with commas between them. And what they drink.

/** One row of a person's card. */
export function WordsField({ label, value, onChange, placeholder = 'Separate with commas' }: {
  label: string; value: string; onChange: (v: string) => void; placeholder?: string
}) {
  return (
    <label className="block px-4 pt-2.5 pb-1">
      <span className="text-footnote font-semibold text-secondary">{label}</span>
      <input value={value} onChange={(e) => onChange(e.target.value)} placeholder={placeholder} className="block min-h-9 w-full bg-transparent" />
    </label>
  )
}

/** Whether somebody is 21, and what they say about drinks: two more rows of a person's card. */
export function DrinkFields({ who, ofAge, onOfAge, notes, onNotes }: {
  who: string; ofAge: boolean; onOfAge: (v: boolean) => void; notes: string; onNotes: (v: string) => void
}) {
  return (
    <>
      <label className="flex min-h-13 items-center gap-3 px-4 py-2">
        <input type="checkbox" checked={ofAge} onChange={(e) => onOfAge(e.target.checked)} className="check" />
        <span className="min-w-0 flex-1">
          <span className="block">21+</span>
          <span className="block text-footnote text-secondary">Wine, beer and cocktails can be suggested for {who}</span>
        </span>
      </label>
      <WordsField label="Drink Notes" value={notes} onChange={onNotes} placeholder="Dry reds, no gin" />
    </>
  )
}

/** The same lists, to read only. */
export function PreferencesSummary({ of }: { of: Preferences & Partial<Drinks> }) {
  const rows = [['Likes', of.likes], ['Dislikes', of.dislikes], ['Dietary Restrictions', of.dietaryRestrictions],
    ['Drinks', [of.isOfDrinkingAge ? '21+' : '', of.drinkNotes ?? ''].filter(Boolean)]] as const
  if (rows.every(([, words]) => words.length === 0)) return <p className="text-subhead text-secondary">Nothing yet.</p>
  return (
    <dl className="space-y-1 text-subhead">
      {rows.filter(([, words]) => words.length > 0).map(([label, words]) => (
        <div key={label}>
          <dt className="inline font-semibold">{label}: </dt>
          <dd className="inline">{csv(words)}</dd>
        </div>
      ))}
    </dl>
  )
}
