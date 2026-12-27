import { createContext, useContext } from 'react'

// App-wide "Claude is working" state. A single household job runs at a time (enforced server-side).
// The popup re-shows on every page load / refresh while a job runs, so it can never be lost.
type GenState = {
  active: boolean
  title: string
  progress: string[]
  completedAt: number          // bumps each time a job finishes — pages watch this to reload
  begin: (title: string, giveBack: () => void, newWeek?: boolean) => void   // giveBack puts what was typed back, to try again after a failure
}
export const GenerationContext = createContext<GenState | null>(null)
export const useGeneration = () => useContext(GenerationContext)!
