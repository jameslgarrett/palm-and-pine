import { useEffect, useState } from 'react'
import { api, type RecipeSummary } from './api'
import { Icon } from './Icon'
import { Chip } from './ui'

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
