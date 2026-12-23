// Shared food imagery: use a recipe's featured image when present, otherwise a
// deterministic emoji-on-gradient tile so EVERY recipe shows something visual.
import { useState } from 'react'

const EMOJI: [string, string][] = [
  ['taco', '🌮'], ['burrito', '🌯'], ['carnitas', '🌮'], ['fajita', '🌮'], ['salad', '🥗'],
  ['salmon', '🐟'], ['cod', '🐟'], ['tilapia', '🐟'], ['fish', '🐟'], ['shrimp', '🦐'],
  ['scallop', '🦪'], ['chicken', '🍗'], ['turkey', '🦃'], ['steak', '🥩'], ['beef', '🥩'],
  ['carne', '🥩'], ['pork', '🥓'], ['bacon', '🥓'], ['soup', '🍲'], ['stew', '🍲'],
  ['chili', '🌶️'], ['curry', '🍛'], ['stir', '🥘'], ['pasta', '🍝'], ['egg', '🍳'],
  ['pizza', '🍕'], ['bowl', '🥣'], ['wrap', '🌯'], ['roast', '🍖'], ['broccoli', '🥦'],
  ['asparagus', '🌿'], ['cobb', '🥗'], ['tofu', '🍱'], ['zoodle', '🥒'], ['zucchini', '🥒'],
]

const TILES = [
  'from-orange-300 to-rose-400', 'from-amber-200 to-orange-400', 'from-sky-300 to-indigo-400',
  'from-teal-200 to-cyan-500', 'from-pink-300 to-fuchsia-400', 'from-lime-200 to-emerald-400',
]

function foodEmoji(name: string) {
  const n = (name ?? '').toLowerCase()
  for (const [k, e] of EMOJI) if (n.includes(k)) return e
  return '🍽️'
}

/** Fills its box with the recipe's photo, or an emoji tile when there is no photo or it can't load. */
export function FoodImage({ name, imageUrl, className = 'h-24', emojiClass = 'text-5xl' }: {
  name: string; imageUrl?: string | null; className?: string; emojiClass?: string
}) {
  const [failedUrl, setFailedUrl] = useState('')
  if (imageUrl && imageUrl !== failedUrl) {
    return (
      <div className={`${className} overflow-hidden bg-fill`}>
        <img src={imageUrl} alt="" loading="lazy" className="h-full w-full object-cover" onError={() => setFailedUrl(imageUrl)} />
      </div>
    )
  }
  const tile = TILES[[...name].reduce((n, c) => n + c.charCodeAt(0), 0) % TILES.length]
  return (
    <div className={`${className} flex items-center justify-center overflow-hidden bg-gradient-to-br ${tile}`}>
      <span className={emojiClass} aria-hidden="true">{foodEmoji(name)}</span>
    </div>
  )
}
