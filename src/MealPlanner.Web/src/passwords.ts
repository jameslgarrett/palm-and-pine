import { Refusal } from './api'

/** The server's rules (ASP.NET Core Identity's, with the length from Program.cs), said before someone has to run into them. */
export const PASSWORD_RULES = 'At least 8 characters, with a capital letter, a small letter, a number and a symbol.'

/** Why a password or a new account was refused, in words for the person who typed it. */
export function refusalText(e: unknown): string {
  if (!(e instanceof Refusal)) return 'Could not reach the server. Make sure the app is running and try again.'
  if (e.reasons.PasswordMismatch) return 'The current password is not right.'
  if (e.reasons.DuplicateUserName) return 'There is already an account with this email. Sign in with it instead.'
  const missing = RULES.filter(([code]) => e.reasons[code]).map(([, words]) => words)
  if (missing.length) return `The new password still needs ${missing.length > 1 ? `${missing.slice(0, -1).join(', ')} and ` : ''}${missing.at(-1)}.`
  return Object.values(e.reasons).flat().join(' ')
}

const RULES = [
  ['PasswordTooShort', 'at least 8 characters'], ['PasswordRequiresUpper', 'a capital letter'], ['PasswordRequiresLower', 'a small letter'],
  ['PasswordRequiresDigit', 'a number'], ['PasswordRequiresNonAlphanumeric', 'a symbol'],
]
