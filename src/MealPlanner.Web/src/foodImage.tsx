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

/** Fills its box with the household's own photo, the picture from the recipe's page, or an emoji tile: the first that loads. */
export function FoodImage({ recipe, className = 'h-24', emojiClass = 'text-5xl' }: {
  recipe?: { name: string; photoUrl?: string | null; imageUrl?: string | null }; className?: string; emojiClass?: string
}) {
  const [failed, setFailed] = useState<string[]>([])
  const url = [recipe?.photoUrl, recipe?.imageUrl].find((u) => u && !failed.includes(u))
  if (url) {
    return (
      <div className={`${className} overflow-hidden bg-fill`}>
        <img src={url} alt="" loading="lazy" className="h-full w-full object-cover" onError={() => setFailed((before) => [...before, url])} />
      </div>
    )
  }
  const name = recipe?.name ?? ''
  const tile = TILES[[...name].reduce((n, c) => n + c.charCodeAt(0), 0) % TILES.length]
  return (
    <div className={`${className} flex items-center justify-center overflow-hidden bg-gradient-to-br ${tile}`}>
      <span className={emojiClass} aria-hidden="true">{foodEmoji(name)}</span>
    </div>
  )
}
