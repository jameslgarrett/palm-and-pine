import { useState } from 'react'
import { personal } from './signedInAs'

/** A timer for one time in one step. It keeps when it ends, so it is right again after the phone slept or loaded the page anew. */
export type Timer = { recipeId: string; recipe: string; step: number; minutes: number; ends: number }

export const RINGS_FOR = 60_000
const KEY = 'timers', FORGET_AFTER = 12 * 60 * 60_000

function saved(): Timer[] {
  try {
    return (JSON.parse(personal.getItem(KEY) ?? '[]') as Timer[]).filter((t) => t.ends > Date.now() - FORGET_AFTER)
  } catch { return [] }
}

export const isSame = (a: Omit<Timer, 'ends' | 'recipe'>, b: Timer) => a.recipeId === b.recipeId && a.step === b.step && a.minutes === b.minutes

/** The timers on this device, for every recipe: the rice can be from another one than the chicken. */
export function useTimers() {
  const [timers, setTimers] = useState(saved)
  const keep = (next: Timer[]) => { personal.setItem(KEY, JSON.stringify(next)); setTimers(next) }
  return {
    timers,
    start(timer: Omit<Timer, 'ends'>) {
      allowSound()
      keep([...saved().filter((t) => !isSame(timer, t)), { ...timer, ends: Date.now() + timer.minutes * 60_000 }])
    },
    stop: (timer: Timer) => keep(saved().filter((t) => !isSame(timer, t))),
  }
}

let audio: AudioContext | undefined

/** Phones let a page make a sound only after a tap, so this has to be called on one. */
export function allowSound() {
  audio ??= new AudioContext()
  void audio.resume()
}

/** Three short tones. No sound file is needed for that. */
export function ring() {
  navigator.vibrate?.([200, 100, 200, 100, 200])
  if (!audio) return
  void audio.resume()
  for (const after of [0, 0.3, 0.6]) {
    const tone = audio.createOscillator(), volume = audio.createGain(), at = audio.currentTime + after
    tone.frequency.value = 880
    volume.gain.setValueAtTime(0.4, at)
    volume.gain.exponentialRampToValueAtTime(0.001, at + 0.25)
    tone.connect(volume).connect(audio.destination)
    tone.start(at)
    tone.stop(at + 0.25)
  }
}

/** Keeps the screen from turning off, where the browser can: only on a secure address (https). Returns how to end it. */
export function keepScreenOn() {
  let lock: WakeLockSentinel | undefined, over = false
  // The browser ends it when the page is hidden, so ask again when it is back.
  const ask = () => {
    if (document.visibilityState !== 'visible') return
    navigator.wakeLock?.request('screen').then((l) => { if (over) void l.release(); else lock = l }, () => {})
  }
  ask()
  document.addEventListener('visibilitychange', ask)
  return () => { over = true; document.removeEventListener('visibilitychange', ask); void lock?.release() }
}
