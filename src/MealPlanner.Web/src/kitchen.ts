import type { KitchenLink } from './api'

/** This app's address as another device can open it. "localhost" means nothing there, so it becomes this computer's name. */
export function shareableOrigin(lanHost: string | null) {
  const { protocol, hostname, port, origin } = window.location
  const onThisComputer = hostname === 'localhost' || hostname === '127.0.0.1'
  return onThisComputer && lanHost ? `${protocol}//${lanHost}${port ? `:${port}` : ''}` : origin
}

// Addresses under the household's kitchen link (server-rendered, no sign-in). See docs/homeview.md.
export function kitchenUrl(link: KitchenLink, path = '') {
  return `${shareableOrigin(link.lanHost)}/kitchen/${link.token}${path}`
}
