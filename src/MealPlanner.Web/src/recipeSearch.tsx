import { useEffect, useState } from 'react'
import { api, type RecipeSummary } from './api'
import { Icon } from './Icon'
import { Chip, PopUp } from './ui'

/** What every search for recipes looks through. */
export const SEARCH_RECIPES = 'Search by name or ingredient'

/** Filter for the recipes that use the food under Use Up First. It is only there while there is some. */
export function UseUpChip({ on, onClick }: { on: boolean; onClick: () => void }) {
  const [some, setSome] = useState(false)
  useEffect(() => {
    let left = false
    api.useUp().then((food) => { if (!left) setSome(food.length > 0) }).catch(() => {})
    return () => { left = true }
  }, [])
  return some || on ? <Chip on={on} onClick={onClick}><Icon name="clock" className="size-4" />Use Up First</Chip> : null
}

/** Filter for the household's own tags. It is only there once a recipe has one. */
export function TagFilter({ tags, value, onChange }: { tags: string[]; value: string; onChange: (tag: string) => void }) {
  // The tag on a recipe can be written in another way than in this list, and is the same one all the same.
  const chosen = value && (tags.find((t) => t.toLowerCase() === value.toLowerCase()) ?? value)
  const options = !chosen || tags.includes(chosen) ? tags : [chosen, ...tags]
  if (options.length === 0) return null
  return (
    <PopUp label="Tag" value={chosen} onChange={onChange} active={!!chosen}>
      <option value="">All Tags</option>
      {options.map((t) => <option key={t} value={t}>{t}</option>)}
    </PopUp>
  )
}

/** Why a recipe was found, when its name doesn't say it. */
export function WhyFound({ recipe }: { recipe: RecipeSummary }) {
  const { usesUp = [], with: inside = [] } = recipe
  return (
    <>
      {usesUp.length > 0 && <span className="block text-green">Uses up {usesUp.join(', ')}</span>}
      {inside.length > 0 && <span className="block">With {inside.join(', ')}</span>}
    </>
  )
}
