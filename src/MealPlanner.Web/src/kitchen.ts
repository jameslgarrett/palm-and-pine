import type { InvitationLink, KitchenLink } from './api'
import { worksFromAnywhere } from './claudeDesktop'

/** This app's address as another device can open it. "localhost" means nothing there, so it becomes this computer's name. */
export function shareableOrigin(lanHost: string | null) {
  const { protocol, hostname, port, origin } = window.location
  const onThisComputer = hostname === 'localhost' || hostname === '127.0.0.1'
  return onThisComputer && lanHost ? `${protocol}//${lanHost}${port ? `:${port}` : ''}` : origin
}

/**
 * A link that is sent to a person, who may be anywhere. It starts with the app's address away from home, when whoever runs the
 * app said what that is (docs/remote-access.md): opened at home, the app can't tell. Otherwise it starts with the address that
 * is open, and that one only opens on the home network unless it is a web address.
 */
export function linkToSend(link: Pick<InvitationLink, 'lanHost' | 'remoteAddress'>, path: string) {
  return {
    url: `${link.remoteAddress ?? shareableOrigin(link.lanHost)}${path}`,
    opensOnlyAtHome: !link.remoteAddress && !worksFromAnywhere(),
  }
}

// Addresses under the household's kitchen link (server-rendered, no sign-in). See docs/homeview.md.
export function kitchenUrl(link: KitchenLink, path = '') {
  return `${shareableOrigin(link.lanHost)}/kitchen/${link.token}${path}`
}
