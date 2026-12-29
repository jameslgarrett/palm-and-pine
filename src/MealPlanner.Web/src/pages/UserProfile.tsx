import { api, type PersonProfile } from '../api'
import GuestOf from '../GuestOf'
import NotificationSettings from '../NotificationSettings'
import { ProfileForm } from '../ProfileForm'
import ReminderSettings from '../ReminderSettings'
import { SignOutButton } from '../SignOutButton'
import { somebodyElse, theirName } from '../signedInAs'
import { Group, Page } from '../ui'
import { UsageStatistics } from '../UsageStatistics'
import { useAuth } from '../useAuth'
import ChangePassword from './ChangePassword'

export default function UserProfile() {
  const auth = useAuth()
  const hasCard = auth.tenants.length > 0

  async function save(p: PersonProfile) {
    const saved = await api.updateMe(p)
    await auth.refresh()
    return saved
  }

  return (
    <Page title="Your Profile">
      <ProfileForm own photo={auth.photo} onPhoto={auth.savePhoto} load={api.me} save={save}
        emailLocked={!!somebodyElse} emailNote={somebodyElse ? `Only ${theirName} can change the email they sign in with.` : undefined} />

      {somebodyElse ? (
        <>
          {hasCard && <ReminderSettings />}
          <p className="px-4 text-footnote text-secondary">Their password, notifications and where their profile is used are only for {theirName}, so they aren’t shown here.</p>
        </>
      ) : (
        <>
          <GuestOf />

          <NotificationSettings />
          {hasCard && <ReminderSettings />}

          <UsageStatistics />

          <ChangePassword />
        </>
      )}

      <Group><SignOutButton className="block min-h-12 w-full px-4 text-red" /></Group>
    </Page>
  )
}
