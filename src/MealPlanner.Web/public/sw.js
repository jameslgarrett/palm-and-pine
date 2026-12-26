// Shows notifications while the app is closed. The browser starts this file by itself when one arrives. It keeps no copy of
// the app, so it can't show an old version of it. What arrives here is written in Notice.cs.

self.addEventListener('install', () => self.skipWaiting())
self.addEventListener('activate', (event) => event.waitUntil(self.clients.claim()))

self.addEventListener('push', (event) => {
  const { title, body, page, topic } = event.data.json()
  event.waitUntil(self.registration.showNotification(title, { body, tag: topic, icon: '/icon-512.png', data: { page } }))
})

// Always a page of its own: one that is open already can have an unsaved recipe in it, and doesn't show what is new.
self.addEventListener('notificationclick', (event) => {
  event.notification.close()
  event.waitUntil(self.clients.openWindow(event.notification.data.page))
})
