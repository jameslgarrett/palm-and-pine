import type { DaySum, WeekNutrition } from './api'
import { Icon } from './Icon'
import { eachDay, grams } from './nutrition'

/** What one person eats that day, with one serving of each meal. Nothing in a week where no recipe says it, unless there is a goal. */
export function DayNutrition({ week, date }: { week?: WeekNutrition; date: string }) {
  const day = week?.days.find((d) => d.date === date)
  if (!week || !day || !eachDay(week)) return null
  const { carbs, calories } = day
  const missing = [...new Set([...carbs.missing, ...calories.missing])]
  const over = week.carbGoal && carbs.total ? carbs.total - week.carbGoal : 0
  const sums = [
    sum(carbs, (n) => (week.carbGoal && over <= 0 ? `${n} of ${grams(week.carbGoal)} carbs` : `${grams(n)} carbs`)),
    sum(calories, (n) => `${n.toLocaleString()} calories`),
  ].filter(Boolean)
  return (
    <div className="px-4 py-2.5 text-footnote text-secondary">
      <p className={over > 0 ? 'font-medium text-orange' : ''}>
        {over > 0 && <Icon name="alert" className="mr-1 inline size-4 align-[-0.2em]" />}
        {sums.length > 0 ? sums.join(' · ') : 'Carbs and calories not known'}
        {over > 0 && <span className="block">{grams(over)} over your goal for a day</span>}
      </p>
      {sums.length > 0 && missing.length > 0 && <p>Not known: {missing.join(', ')}</p>}
    </div>
  )
}

const sum = ({ total, missing }: DaySum, words: (n: number) => string) => total !== null && `${missing.length > 0 ? 'At least ' : ''}${words(total)}`

/** The week in one line, from the days on which every meal says it. */
export function AverageDay({ week }: { week?: WeekNutrition }) {
  if (!week || !eachDay(week) || (week.averageCarbs === null && week.averageCalories === null)) return null
  const known = week.days.filter((d) => d.carbs.missing.length === 0 || d.calories.missing.length === 0).length
  return (
    <p className="px-1 text-subhead text-secondary">
      Average day per person: {[week.averageCarbs !== null && `${grams(week.averageCarbs)} carbs`, week.averageCalories !== null && `${week.averageCalories.toLocaleString()} calories`].filter(Boolean).join(' · ')}
      {known < week.days.length && ` (${known} of ${week.days.length} days known)`}
    </p>
  )
}
