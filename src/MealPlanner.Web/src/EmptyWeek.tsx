import { did } from './analytics'
import { useVersion } from './versions'

/** The first words of a week without meals. There are two versions, to see with which one more people plan the week. */
export function EmptyWeek() {
  const version = useVersion('empty-week', (seen) => did('empty week seen', seen))
  return (
    <div>
      <h2 className="text-title font-bold">No Plan Yet</h2>
      <p className={`text-subhead text-secondary ${version ? '' : 'invisible'}`}>
        {version === 'B' ? 'Claude plans it in a few minutes, and you can change every meal afterwards.' : 'Let Claude plan the week, or choose the meals yourself.'}
      </p>
    </div>
  )
}
