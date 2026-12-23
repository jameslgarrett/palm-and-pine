// A day's meals in the order they are eaten, the same order as MealSlot.DayOrder on the server.
export const SLOTS = ['Breakfast', 'Lunch', 'Dinner'] as const
export type Slot = (typeof SLOTS)[number]

export const bySlot = (a: { slot: string }, b: { slot: string }) =>
  SLOTS.indexOf(a.slot as Slot) - SLOTS.indexOf(b.slot as Slot)
