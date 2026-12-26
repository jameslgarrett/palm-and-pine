import { api, HttpError } from './api'
import { deviceId, forgetDevice, rememberDevice } from './notificationDevice'

/** Whether this browser gets notifications, or what stands in the way. */
export type NotificationState = 'on' | 'off' | 'blocked' | 'insecure' | 'homeScreen' | 'unsupported'

// An iPad calls itself a Mac, but no Mac has a touch screen.
const isApplePhone = () => /iPhone|iPad/.test(navigator.userAgent) || (navigator.userAgent.includes('Macintosh') && navigator.maxTouchPoints > 1)

export async function notificationState(): Promise<NotificationState> {
  if (!window.isSecureContext) return 'insecure'
  if (!('serviceWorker' in navigator && 'PushManager' in window && 'Notification' in window)) return isApplePhone() ? 'homeScreen' : 'unsupported'
  if (Notification.permission === 'denied') return 'blocked'
  const id = deviceId()
  const registration = await navigator.serviceWorker.getRegistration('/')
  if (!id || Notification.permission !== 'granted' || !(await registration?.pushManager.getSubscription())) return 'off'
  try { await api.notificationDevice(id); return 'on' }
  catch (e) { if (e instanceof HttpError && e.status === 404) return 'off'; throw e }   // the server has forgotten this device
}

/** Call it from a tap: that is the only time a browser asks. */
export async function turnOnNotifications(): Promise<NotificationState> {
  if ((await Notification.requestPermission()) !== 'granted') return notificationState()
  await navigator.serviceWorker.register('/sw.js')
  const { pushManager } = await navigator.serviceWorker.ready
  const { publicKey } = await api.notificationKey()
  await (await pushManager.getSubscription())?.unsubscribe()   // it may be from another key, or another account
  const { endpoint, keys } = (await pushManager.subscribe({ userVisibleOnly: true, applicationServerKey: bytes(publicKey) })).toJSON()
  const { id } = await api.addNotificationDevice({ address: endpoint!, publicKey: keys!.p256dh, secret: keys!.auth, site: window.location.origin })
  rememberDevice(id)
  return 'on'
}

export async function turnOffNotifications(): Promise<NotificationState> {
  await forgetDevice()
  return notificationState()
}

function bytes(base64url: string) {
  return Uint8Array.from(atob(base64url.replaceAll('-', '+').replaceAll('_', '/')), (c) => c.charCodeAt(0))
}
