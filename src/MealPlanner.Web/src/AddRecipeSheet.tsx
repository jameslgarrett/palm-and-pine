import { useState } from 'react'
import { Link, useNavigate } from 'react-router'
import { api, type RecipeImport } from './api'
import { Spinner } from './Spinner'
import { Sheet } from './ui'

/** Start a recipe from a web page's link, or from an empty form. Nothing is saved until the form is. */
export function AddRecipeSheet({ onClose }: { onClose: () => void }) {
  const nav = useNavigate()
  const [url, setUrl] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [found, setFound] = useState<RecipeImport | null>(null)   // only kept when there is something to decide first

  const openForm = (page: RecipeImport) => nav('/recipes/new', { state: page })

  async function read() {
    setBusy(true); setError(''); setFound(null)
    try {
      const page = await api.importRecipe(url)
      if (page.recipe && !page.alreadySaved) openForm(page)
      else setFound(page)
    } catch (e) {
      setError(e instanceof Error && e.message.startsWith('400')
        ? 'That address can’t be used. Enter the address of a public web page, starting with https://.'
        : 'Something went wrong. Please try again.')
    } finally { setBusy(false) }
  }

  return (
    <Sheet title="Add a Recipe" onClose={onClose}>
      <div className="space-y-4 overflow-y-auto px-4 pb-6">
        <form onSubmit={(e) => { e.preventDefault(); read() }} className="space-y-3">
          <label className="block space-y-2">
            <span className="px-1 text-subhead font-semibold text-secondary">From a Web Page</span>
            <input value={url} onChange={(e) => { setUrl(e.target.value); setError(''); setFound(null) }} inputMode="url" autoCapitalize="none" autoCorrect="off"
              spellCheck={false} autoFocus placeholder="Paste the recipe’s link" aria-label="Recipe link" className="field" />
          </label>
          <button type="submit" disabled={busy || !url.trim()} className="btn w-full bg-tint-fill text-white">{busy ? <><Spinner />Reading the Page…</> : 'Get Recipe'}</button>
        </form>

        <div role="status" className="empty:hidden">
          {error && <p className="px-1 text-red">{error}</p>}
          {found?.alreadySaved && (
            <div className="card space-y-3 p-4">
              <p>You already saved this page as <strong>{found.alreadySaved.name}</strong>.</p>
              <div className="flex flex-wrap gap-2">
                <Link to={`/cook/${found.alreadySaved.id}`} className="btn bg-tint-fill text-white">Open It</Link>
                <button type="button" onClick={() => openForm(found)} className="btn bg-fill">Add Another Copy</button>
              </div>
            </div>
          )}
          {found && !found.recipe && !found.alreadySaved && (
            <div className="card space-y-3 p-4">
              <p>{found.problem} You can type the recipe in instead. Its link is kept.</p>
              <button type="button" onClick={() => openForm(found)} className="btn bg-tint-fill text-white">Type It In</button>
            </div>
          )}
        </div>

        {!found && <Link to="/recipes/new" className="btn w-full bg-fill">Type It In Myself</Link>}
      </div>
    </Sheet>
  )
}
