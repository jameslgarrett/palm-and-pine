// Which of the account's devices this browser is. Apart from notifications.ts, because signing out needs it too.
const KEY = 'notificationDevice'

export const deviceId = () => localStorage.getItem(KEY)
export const rememberDevice = (id: string) => localStorage.setItem(KEY, id)

/** Ends notifications here. The browser does that by itself, so it also works when the server can't be reached. */
export async function forgetDevice() {
  const id = deviceId()
  if (!id) return
  const token = localStorage.getItem('token')   // now, because signing out removes it
  localStorage.removeItem(KEY)
  const told = fetch(`/api/notifications/devices/${id}`, { method: 'DELETE', headers: { Authorization: `Bearer ${token}` }, keepalive: true }).catch(() => {})
  const registration = await navigator.serviceWorker?.getRegistration('/')
  await (await registration?.pushManager.getSubscription())?.unsubscribe()
  await told
}
