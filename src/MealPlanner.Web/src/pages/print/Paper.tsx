import { type ReactNode } from 'react'
import { useTitle } from '../../useTitle'

/** A page to print. It stays light, also on a dark screen (data-paper in index.css). */
export function Paper({ title, children }: { title: string; children: ReactNode }) {
  useTitle(title)
  return <main data-paper className="mx-auto max-w-3xl p-8 text-stone-900 print:p-0">{children}</main>
}

/** Instead of what was to be printed: why it isn't there, or not yet. */
export function PaperNote({ title, children }: { title: string; children: ReactNode }) {
  return <Paper title={title}><h1 className="text-3xl font-bold">{title}</h1><p className="mt-2 text-stone-600">{children}</p></Paper>
}
