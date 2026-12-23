import { useState } from 'react'
import { Link } from 'react-router'
import { api, type KitchenLink } from './api'
import { kitchenUrl } from './kitchen'
import { LinkActions } from './LinkActions'
import { Icon } from './Icon'

// Cook mode: the sign-in-free page for this recipe, which Safari on HomeView can turn into its own step-by-step view.
export function CookOnHomeView({ recipeId, name }: { recipeId: string; name: string }) {
  const [link, setLink] = useState<KitchenLink | null>(null)
  const [failed, setFailed] = useState(false)

  function load(open: boolean) {
    if (open && !link) api.kitchenLink().then((l) => { setLink(l); setFailed(false) }).catch(() => setFailed(true))
  }

  return (
    <details onToggle={(e) => load(e.currentTarget.open)} className="group card px-4 print:hidden">
      <summary className="flex min-h-12 list-none items-center justify-between font-semibold [&::-webkit-details-marker]:hidden">
        Cook on HomeView<Icon name="down" className="size-5 text-secondary group-open:rotate-180" />
      </summary>
      <div className="space-y-3 pb-4 text-subhead text-secondary">
        {failed && <p role="alert" className="text-red">Could not load the kitchen link.</p>}
        {link && !link.token && (
          <p>First, turn on the kitchen link in <Link to="/settings" className="text-tint underline">Household settings</Link>.</p>
        )}
        {link?.token && (
          <>
            <p>Open this page in Safari on your iPhone and hold it near HomeView, then tap the recipe button and Start Cooking.</p>
            <LinkActions url={kitchenUrl(link, `/recipe/${recipeId}`)} title={name} openLabel="Open Recipe" />
          </>
        )}
      </div>
    </details>
  )
}
