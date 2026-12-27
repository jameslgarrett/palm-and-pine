// Runs in the browser, apart from the pages. It keeps a copy of the app for a store without reception, and shows notifications
// while the app is closed.

self.addEventListener('install', () => self.skipWaiting())
self.addEventListener('activate', (event) => event.waitUntil(self.clients.claim()))

// ---- A copy of the app ----
// The server's version comes first, so nobody gets an old one while the server can be reached. The household's data is never
// in here. What the app needs of that without a connection is in keptGroceries.ts.

const COPY = 'app'
const PATIENCE_MS = 4_000     // a weak signal can take minutes, and then the copy is better
const LOST_FOR_MS = 20_000    // the page's other files come from the copy at once, or each of them would wait as long
let lostAt = 0

self.addEventListener('fetch', (event) => {
  const name = nameOf(event.request.url, event.request)
  if (name) event.respondWith(answer(event, name))
})

// The page that starts this for the first time was loaded without it, so it tells what it is made of.
self.addEventListener('message', (event) => event.waitUntil(keep(event.data.keep)))

/** What a file is called in the copy, or nothing for what doesn't belong in it. */
function nameOf(url, { method = 'GET', mode } = {}) {
  const { origin, pathname, searchParams } = new URL(url)
  if (method !== 'GET' || origin !== self.location.origin || /^\/(api|auth|kitchen)\//.test(pathname)) return undefined
  if (mode === 'navigate' && !pathname.includes('.')) return '/'   // all pages of the app are the same file
  for (const version of ['v', 't']) searchParams.delete(version)     // a new version takes the place of the old one
  return pathname + (searchParams.toString() && `?${searchParams}`)
}

async function answer(event, name) {
  const copy = await (await caches.open(COPY)).match(name, { ignoreVary: true })
  if (copy && event.request.mode !== 'navigate' && Date.now() - lostAt < LOST_FOR_MS) return copy
  const asked = fetch(event.request)
  event.waitUntil(asked.then((response) => save(name, response)).catch(() => {}))
  if (!copy) return asked
  const response = await Promise.race([asked.catch(() => undefined), new Promise((resolve) => setTimeout(resolve, PATIENCE_MS))])
  const reached = response && response.status < 500   // with a tunnel, something answers even when the computer at home is off
  lostAt = reached ? 0 : Date.now()
  return reached ? response : copy
}

async function save(name, response) {
  if (response.status === 200) await (await caches.open(COPY)).put(name, response.clone())
}

async function keep(urls) {
  const copy = await caches.open(COPY)
  await Promise.all(urls.map(async (url) => {
    const name = nameOf(url)
    if (name && !(await copy.match(name, { ignoreVary: true }))) await save(name, await fetch(url))
  }))
}

// ---- Notifications ----
// The browser starts this file by itself when one arrives. What arrives here is written in Notice.cs.

self.addEventListener('push', (event) => {
  const { title, body, page, topic } = event.data.json()
  event.waitUntil(self.registration.showNotification(title, { body, tag: topic, icon: '/icon-512.png', data: { page } }))
})

// Always a page of its own: one that is open already can have an unsaved recipe in it, and doesn't show what is new.
self.addEventListener('notificationclick', (event) => {
  event.notification.close()
  event.waitUntil(self.clients.openWindow(event.notification.data.page))
})
