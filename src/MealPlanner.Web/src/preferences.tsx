import type { Preferences } from './api'
import { csv } from './words'

// What somebody eats: three lists of words, typed with commas between them.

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

/** The same three lists, to read only. */
export function PreferencesSummary({ of }: { of: Preferences }) {
  const rows = [['Likes', of.likes], ['Dislikes', of.dislikes], ['Dietary Restrictions', of.dietaryRestrictions]] as const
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
