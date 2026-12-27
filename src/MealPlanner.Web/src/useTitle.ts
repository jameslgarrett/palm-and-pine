import { useEffect } from 'react'

const APP = 'Palm & Pine'

/** What this page is called in the tab, in the browser's history and as a saved PDF. A screen reader says it first. */
export function useTitle(title: string) {
  useEffect(() => {
    document.title = `${title} – ${APP}`
    return () => { document.title = APP }
  }, [title])
}
