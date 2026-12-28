import { somebodyElse } from './signedInAs'
import { backToMyAccount } from './api'
import { useAuth } from './useAuth'

/** Signs out. A master admin who is signed in as somebody else goes back to their own account with it, and stays signed in there. */
export function SignOutButton({ className }: { className: string }) {
  const { signOut } = useAuth()
  return <button type="button" onClick={somebodyElse ? backToMyAccount : signOut} className={className}>{somebodyElse ? 'Back to My Account' : 'Sign Out'}</button>
}
