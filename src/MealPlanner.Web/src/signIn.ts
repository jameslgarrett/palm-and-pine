// The sign-in is a pair of tokens in localStorage, shared by every open tab. The access token (`token`) goes with each
// request and lasts an hour. The refresh token gets the next pair and lasts two weeks, so only someone who stays away
// longer than that has to sign in again. No token = show the sign-in page.

import { forgetVisitor } from './analytics'
import { forgetDevice } from './notificationDevice'
import { leaveTo, somebodyElse } from './signedInAs'

/** What the server answers to a sign-in and to a renewal. */
export type Tokens = { accessToken: string; refreshToken: string; expiresIn: number }

/** `ended`: show the sign-in page. `unreachable`: the server could not be asked for a renewal, so nothing has ended. */
export const signInEvents = new EventTarget()

const RENEW_EARLY_MS = 60_000
const RENEWAL_TIMEOUT_MS = 20_000 // every request waits for a renewal, so one lost answer must not hold them all up

export const accessToken = () => localStorage.getItem('token')
export const isLoggedIn = () => !!accessToken()
/** By this device's clock. If that is wrong, the server still refuses the token (see send() in api.ts). */
export const isRunningOut = () => Date.now() > Number(localStorage.getItem('tokenExpires') ?? Infinity) - RENEW_EARLY_MS

export function startSignIn(email: string, tokens: Tokens) {
  // The household stays remembered when a sign-in ends by itself, but only for the person who chose it.
  const before = localStorage.getItem('signedInAs')
  if (before && before.toLowerCase() !== email.toLowerCase()) localStorage.removeItem('activeTenant')
  rememberPerson(email)
  save(tokens)
}

export function rememberPerson(email: string) {
  localStorage.setItem('signedInAs', email)
}

/** Signing out also forgets who it was and which household they had open, and ends their notifications here. */
export function signOut() {
  forgetDevice()
  forgetVisitor()
  localStorage.removeItem('activeTenant')
  localStorage.removeItem('signedInAs')
  endSignIn()
}

/** The server no longer accepts this sign-in. */
export function endSignIn() {
  // The refresh token goes first, so that a tab that is renewing right now sees that it must not save.
  for (const key of ['refreshToken', 'tokenExpires', 'token', 'timers', 'groceryLists', 'unsentGroceries']) localStorage.removeItem(key)
  signInEvents.dispatchEvent(new Event('ended'))
  if (somebodyElse) leaveTo('/')   // being signed in as them was part of it
}

let renewal: Promise<boolean> | undefined

/** Replaces the access token `used`. Answers whether there is a sign-in now, and throws if the server can't be reached. */
export async function renewSignIn(used: string): Promise<boolean> {
  // Another request or another tab has renewed it already, or the person signed out.
  if (accessToken() !== used) return isLoggedIn()
  return (renewal ??= askForRenewal().finally(() => { renewal = undefined }))
}

async function askForRenewal(): Promise<boolean> {
  const refreshToken = localStorage.getItem('refreshToken')
  const renewed = refreshToken ? await fetchRenewal(refreshToken) : undefined
  // Someone signed out, signed in or renewed while we waited, here or in another tab. Saving now would undo that.
  // Two tabs may renew at the same time: the server accepts a refresh token more than once.
  if (localStorage.getItem('refreshToken') !== refreshToken) return isLoggedIn()
  if (renewed) save(renewed)
  else endSignIn()
  return !!renewed
}

/** The new tokens, or nothing when the server refuses. */
async function fetchRenewal(refreshToken: string): Promise<Tokens | undefined> {
  try {
    const res = await fetch('/auth/refresh', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ refreshToken }),
      signal: AbortSignal.timeout(RENEWAL_TIMEOUT_MS),
    })
    if (res.status === 401) return undefined
    if (!res.ok) throw new Error(`${res.status} ${res.statusText}`)
    return await res.json()
  } catch (e) {
    signInEvents.dispatchEvent(new Event('unreachable'))
    throw e
  }
}

function save(tokens: Tokens) {
  localStorage.setItem('token', tokens.accessToken)
  localStorage.setItem('tokenExpires', String(Date.now() + tokens.expiresIn * 1000))
  // Last, because a new refresh token tells other tabs that the rest is new too.
  localStorage.setItem('refreshToken', tokens.refreshToken)
}
