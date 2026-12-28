// Counts how people use the app, when whoever runs it has asked for that (ANALYTICS in AppHost.cs). Every page goes through these two
// functions, and none of them knows which program draws the funnels. What may be sent is in Tracked.cs, and the API refuses the rest.
// Never put anything in here that says who somebody is or what they eat.

import { somebodyElse } from './signedInAs'

/** What people do. The words after it are the only ones that can be said about it. */
type Did = {
  'signed up': []
  'household joined': []
  'week planned': [how: 'claude' | 'by hand' | 'repeated']
  'shopping done': []
  'dinner cooked': []
  'dinner rated': [verdict: 'Again' | 'Fine' | 'NotAgain']
  'empty week seen': [version: 'A' | 'B']
}

const VISITOR = 'visitor'
const LEFT_OUT = 'notCounted'

export const countsVisits = import.meta.env.VITE_ANALYTICS === 'true'

/** Some browsers ask every site not to follow the person who uses them. */
export const browserAsksNotTo = () =>
  (navigator as { globalPrivacyControl?: boolean }).globalPrivacyControl === true || navigator.doNotTrack === '1'

export const isLeftOut = () => browserAsksNotTo() || localStorage.getItem(LEFT_OUT) !== null

export function leaveOut(out: boolean) {
  if (out) { localStorage.setItem(LEFT_OUT, 'true'); forgetVisitor() }
  else localStorage.removeItem(LEFT_OUT)
}

/** The next person on this device is somebody else. */
export const forgetVisitor = () => localStorage.removeItem(VISITOR)

let page = ''      // that was opened last: where somebody is when they do something
let lastKey = ''

/** @param key Tells one visit to a page from the next. React runs an effect twice while developing, and that is still one visit. */
export function opened(name: string, key: string) {
  if (name + key === lastKey) return
  lastKey = name + key
  page = name
  send({ campaign: campaignIn(window.location.search) })
}

export function did<What extends keyof Did>(what: What, ...[detail]: Did[What]) {
  send({ event: what, detail })
}

function send(what: { event?: string; detail?: string; campaign?: Campaign }) {
  if (!countsVisits || isLeftOut() || somebodyElse) return   // a master admin who helps somebody isn't that person using the app
  // Nobody waits for it, and nobody has to know when it fails. `keepalive`: it still arrives when the page is closed right after.
  fetch('/api/events', {
    method: 'POST', keepalive: true, headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ visitor: visitor(), page, ...what }),
  }).catch(() => {})
}

/** Made up here, and only to know that several visits are the same person's. */
export function visitor() {
  const known = localStorage.getItem(VISITOR)
  if (known) return known
  const made = [...crypto.getRandomValues(new Uint8Array(16))].map((b) => b.toString(16).padStart(2, '0')).join('')
  localStorage.setItem(VISITOR, made)
  return made
}

type Campaign = { source: string; medium: string; name: string }

/** Where the link was shared that somebody came with. */
function campaignIn(query: string): Campaign | undefined {
  const said = new URLSearchParams(query)
  const [source, medium, name] = ['utm_source', 'utm_medium', 'utm_campaign'].map((part) => said.get(part)?.toLowerCase() ?? '')
  return source && medium && name ? { source, medium, name } : undefined
}
