import { saveBlob } from './download'
import { leaveTo, personal, SESSION_HEADER, sessionEvents, somebodyElse } from './signedInAs'
import { accessToken, endSignIn, isRunningOut, renewSignIn, startSignIn } from './signIn'

function authHeaders(asMyself: boolean): Record<string, string> {
  const h: Record<string, string> = {}
  const token = accessToken()
  const active = personal.getItem('activeTenant')
  if (token) h['Authorization'] = `Bearer ${token}`
  if (active) h['X-Active-Tenant'] = active
  if (somebodyElse && !asMyself) h[SESSION_HEADER] = somebodyElse.session
  return h
}

/**
 * Sends a request as the signed-in person, or as somebody else when a master admin is signed in as them (signedInAs.ts). A sign-in
 * that has run out is renewed first, or when the server refuses it.
 */
async function send(address: string, init?: RequestInit, asMyself = false): Promise<Response> {
  const request = () => fetch(address, { ...init, headers: { ...authHeaders(asMyself), ...(init?.headers ?? {}) } })
  const unauthorized = () => new Error('unauthorized')

  const old = accessToken()
  if (old && isRunningOut() && !(await renewSignIn(old))) throw unauthorized()

  const used = accessToken()
  let res = await request()
  if (res.status === 401 && used && (await renewSignIn(used))) {
    res = await request()
    if (res.status === 401) endSignIn()
  }
  if (res.status === 401) throw unauthorized()
  if (somebodyElse && res.status === 403) await explainRefusal(res.clone())
  return res
}

/** Has the bar at the top say why, whichever page asked: the session is over, or this is only for the person whose account it is. */
async function explainRefusal(res: Response) {
  if (res.headers.has(SESSION_HEADER)) sessionEvents.dispatchEvent(new Event('over'))
  const words = (await res.json().catch(() => null))?.detail
  if (words) sessionEvents.dispatchEvent(new CustomEvent('refused', { detail: words }))
}

/** Ends being signed in as somebody else. When the server can't be reached, it ends by itself within the hour. */
export async function backToMyAccount() {
  if (!somebodyElse) return
  await send(`/api/admin/sessions/${somebodyElse.session}`, { method: 'DELETE', signal: AbortSignal.timeout(5_000) }, true).catch(() => {})
  leaveTo(somebodyElse.from)
}

/** The server answered, but not with what was asked for. When it can't be reached at all, fetch throws an error of its own. */
export class HttpError extends Error {
  status: number
  constructor(res: Response, words?: string) { super(words ?? `${res.status} ${res.statusText}`); this.status = res.status }
}

async function http<T>(path: string, init?: RequestInit): Promise<T> {
  const res = await send(`/api${path}`, { ...init, headers: { 'Content-Type': 'application/json', ...(init?.headers ?? {}) } })
  if (!res.ok) throw new HttpError(res)
  const answer = await res.text()   // "done" comes with nothing at all, as a 204 or as an empty 200
  return (answer ? JSON.parse(answer) : undefined) as T
}

/** Server-sent events, until the server or `signal` ends them. The browser's own EventSource can't send our sign-in. */
async function* events(path: string, signal: AbortSignal): AsyncGenerator<{ type: string; data: string }> {
  const res = await send(`/api${path}`, { signal })
  if (!res.ok || !res.body) throw new HttpError(res)
  const reader = res.body.getReader()
  const decoder = new TextDecoder()
  let text = ''
  for (;;) {
    const { done, value } = await reader.read()
    if (done) return
    const complete = (text + decoder.decode(value, { stream: true })).split('\n\n')
    text = complete.pop()!   // the start of an event that is still arriving
    for (const event of complete) {
      const field = (name: string) => event.split('\n').find((line) => line.startsWith(`${name}: `))?.slice(name.length + 2) ?? ''
      yield { type: field('event'), data: field('data') }
    }
  }
}

// Fetch a server-generated file (e.g. a PDF) with auth and save it. The filename
// comes from the response's Content-Disposition; `fallback` is used if absent.
async function download(path: string, fallback: string): Promise<void> {
  const res = await send(`/api${path}`)
  if (!res.ok) throw new Error(`${res.status} ${res.statusText}`)
  const cd = res.headers.get('Content-Disposition') ?? ''
  const m = /filename\*?=(?:UTF-8'')?"?([^";]+)"?/i.exec(cd)
  const name = m ? decodeURIComponent(m[1]) : fallback
  saveBlob(name, await res.blob())
}

/** Sends a file as it is. When the server refuses it, the error has the server's own words. */
async function upload<T>(path: string, file: File): Promise<T> {
  return explained<T>(await send(`/api${path}`, { method: 'POST', headers: { 'Content-Type': 'application/zip' }, body: file }))
}

const sendJson = (method: string, path: string, body: unknown) =>
  send(`/api${path}`, { method, headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) })

async function explained<T>(res: Response): Promise<T> {
  if (!res.ok) throw new HttpError(res, (await res.json().catch(() => null))?.detail)
  return res.status === 204 ? (undefined as T) : await res.json()
}

/** For a link that works without a sign-in. A sign-in that is there goes along, and one that has ended is no reason to fail. */
async function forAnyone<T>(path: string, method: string, body: unknown): Promise<T> {
  const init = { method, headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) }
  let res: Response
  try { res = await send(`/api${path}`, init) }
  catch (e) {
    if (!(e instanceof Error && e.message === 'unauthorized')) throw e
    res = await fetch(`/api${path}`, init)
  }
  if (!res.ok) throw new HttpError(res)
  return await res.json()
}

// ---- auth helpers ----
export async function login(email: string, password: string): Promise<void> {
  let res: Response
  try {
    res = await fetch('/auth/login', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ email, password }),
    })
  } catch {
    throw new Error('unreachable') // network/proxy error — not a credential problem
  }
  if (res.status === 400 || res.status === 401) throw new Error('invalid')
  if (res.status === 429) throw new Error('too many')
  if (!res.ok) throw new Error('unreachable')
  startSignIn(email, await res.json())
}

/** The server's reasons for refusing, by its own code for each, such as `PasswordTooShort`. */
export class Refusal extends Error {
  reasons: Record<string, string[]>
  constructor(reasons: Record<string, string[]>) { super('refused'); this.reasons = reasons }
}

async function throwRefusal(res: Response): Promise<never> {
  const reasons = res.status === 400 ? (await res.json().catch(() => null))?.errors : null
  throw reasons ? new Refusal(reasons) : new Error(`${res.status} ${res.statusText}`)
}

/** Makes an account, for someone who was invited. It belongs to no household until it accepts the invitation. */
export async function register(email: string, password: string, invitation: string): Promise<void> {
  const res = await fetch('/auth/register', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', 'X-Invitation': invitation },
    body: JSON.stringify({ email, password }),
  })
  if (!res.ok) await throwRefusal(res)
}

export async function changePassword(oldPassword: string, newPassword: string): Promise<void> {
  const res = await send('/auth/manage/info', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ oldPassword, newPassword }),
  })
  if (!res.ok) await throwRefusal(res)
  // From now on no sign-in of this account can be renewed, on any device. Start a new one here, so this device stays signed
  // in. If that fails the password has still changed, and the sign-in page comes within the hour.
  const { email } = await res.json()
  await login(email, newPassword).catch(() => {})
}
/** Chooses a new password with the link that somebody got who forgot theirs. */
export async function resetPassword(token: string, password: string): Promise<void> {
  const res = await fetch('/api/password-links/use', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ token, password }),
  })
  if (res.status === 404) throw new HttpError(res)
  if (!res.ok) await throwRefusal(res)
}
export function getActiveTenant() {
  return personal.getItem('activeTenant') ?? ''
}
export function setActiveTenant(subdomain: string) {
  personal.setItem('activeTenant', subdomain)
}
export async function ssoProviders(): Promise<string[]> {
  try {
    const res = await fetch('/auth/providers')
    return res.ok ? await res.json() : []
  } catch {
    return []
  }
}

// ---- types ----
export type Tenant = { id: string; name: string; subdomain: string; isActive: boolean }
export type RecipeSummary = {
  id: string; name: string; prepMinutes: number; cookMinutes: number; isLowCarb: boolean
  tags: string[]; timesCooked: number; sourceUrl?: string | null
  imageUrl?: string | null; photoUrl?: string | null   // from the recipe's page, and the household's own
  primaryProtein?: string | null; lastCooked?: string | null
  favoritedBy?: string[]
  again?: string[]; notAgain?: string[]   // who said after a dinner that they would, or wouldn't, have it again
  nutrition?: Nutrition | null
  pageReadAt?: string | null   // when the app looked for nutrition on the recipe's page
  with?: string[]; usesUp?: string[]   // the ingredients that a search found, and the food under Use Up First that it needs
}
/** What one serving has, in kcal and grams. Null is what neither the recipe's page nor a person said. */
export type Nutrition = { calories: number | null; carbs: number | null; fiber: number | null; protein: number | null; fat: number | null }
export type Verdict = 'Again' | 'Fine' | 'NotAgain'
/** A dinner that is over and that whoever is signed in was home for. `said` is null until they say something. */
export type DinnerToRate = { mealId: string; recipeId: string; date: string; said: Verdict | null }
export type Opinion = { memberId: string; name: string; isYou: boolean; verdict: Verdict | null }
/** One serving of each meal of a day. `total` is null when no recipe says it, and at least that much when some don't. */
export type DaySum = { total: number | null; missing: string[] }
export type WeekNutrition = {
  carbGoal: number | null; averageCalories: number | null; averageCarbs: number | null
  days: { date: string; calories: DaySum; carbs: DaySum }[]
}
export type RecipeFilters = { query?: string; tag?: string; protein?: string; maxMinutes?: number; cookedFrom?: string; cookedTo?: string; favoritedBy?: string; useUp?: boolean }
export type KitchenLink = { token: string | null; lanHost: string | null }
// `key` is only there in the answer that made it.
export type ClaudeKey = { madeAt: string | null; address: string; key?: string }
export type EnrichResult = { scanned: number; images: number; times: number; nutrition: number; next: string | null }
export type ManualEntry = { date: string; slot: string; recipeId: string; isEasyNight: boolean }
export type Ingredient = { name: string; amount?: string; category: string; optional: boolean }
export type Step = { order: number; text: string; timerMinutes?: number }
export type Recipe = RecipeSummary & {
  description?: string; defaultServings?: number | null; notes?: string | null; ingredients: Ingredient[]; steps: Step[]
}
// A recipe as the form saves it. An empty protein or category lets the server work it out.
export type RecipeInput = {
  name: string; primaryProtein: string | null; prepMinutes: number; cookMinutes: number; servings: number | null; isLowCarb: boolean
  ingredients: { name: string; amount?: string | null; category: string; optional: boolean }[]
  steps: { text: string; timerMinutes?: number | null }[]
  notes: string | null; tags: string[]; sourceUrl: string | null; imageUrl: string | null; nutrition?: Nutrition | null
}
export type RecipeImport = { sourceUrl: string; recipe: RecipeInput | null; alreadySaved: { id: string; name: string } | null; problem: string | null }
// How much of the recipe to cook for a planned meal. `about` says for whom, and which leftovers are in it.
/** The links themselves are never sent back. Evenings are the busy ones of the next two weeks. */
export type Calendars = { calendars: { id: string; name: string; host: string; problem?: string | null }[]; evenings: string[] }
export type MealBatch = { times: number; about: string; isLeftover: boolean; warnings: FoodWarning[] }
/** Somebody at the table who can't eat what is in a meal, or doesn't like it. Without `who`, it is what the household avoids. */
export type FoodWarning = { who: string | null; cantEat: boolean; foods: string[]; because: string[] }
/** Each table has the recipes with a warning for the people who sit there. `meals` and `dinner` say which table a day has. */
export type FoodWarnings = { days: { date: string; meals: number; dinner: number }[]; tables: Record<string, FoodWarning[]>[] }
export type RecipeMeal = { date: string; slot: string; isLeftover: boolean }
export type PlanEntry = { id: string; date: string; slot: string; recipeId: string; recipe?: RecipeSummary; isEasyNight: boolean; isLeftover: boolean }
export type Plan = { id: string; weekStart: string; status: string; entries: PlanEntry[]; diningOutDates: string[] }
export type MealPlace = { date: string; slot: string; recipe: string | null }
/** Where a planned meal can go. `trades`: what goes the other way. `follow` and `lost`: leftovers that go along, or have no place any more. */
export type MealDays = {
  leftovers: MealPlace[]
  days: { date: string; diningOut: boolean; trades: MealPlace[]; follow: (MealPlace & { to: string })[]; lost: MealPlace[] }[]
}
type MealThatUses = { id: string; date: string; slot: string; recipeId: string; recipe: string }
/** Food to eat before more is bought. `meal` is the first one planned that needs it, and `tooLate` the first one when it is only after `useBy`. */
export type UseUpItem = { id: string; name: string; amount?: string | null; useBy?: string | null; meal?: MealThatUses | null; tooLate?: MealThatUses | null }
/** `meals`: the dinners it is known by. */
export type EarlierWeek = { id: string; weekStart: string; meals: string[] }
/** Where a meal of somebody's own plan gets its recipe. `Choose`: from nowhere yet. */
export type MealSource = 'Choose' | 'Saved' | 'Link' | 'Web' | 'Pasted' | 'Leftovers'
export type SavedRecipe = { id: string; name: string; photoUrl?: string | null; imageUrl?: string | null; sourceUrl?: string | null }
/** `newRecipe` and `leftoverOf` are places in `recipes` and in `meals`. `link` is the one they gave, when its page could not be read. */
export type PreviewMeal = {
  date: string; slot: string; wrote: string; source: MealSource
  recipeId: string | null; newRecipe: number | null; leftoverOf: number | null; link: string | null; note: string | null
}
/** What somebody wrote about a week they planned themselves. Without `preview`, nobody has read it yet. */
export type OwnPlan = {
  id: string; text: string; saved: SavedRecipe[]
  preview: { meals: PreviewMeal[]; recipes: RecipeInput[]; diningOut: string[]; groceriesBought: boolean; notes: string[] } | null
}
/** That week as they agreed to it. */
export type OwnWeek = {
  replaces: string | null; groceriesBought: boolean; diningOut: string[]; recipes: RecipeInput[]
  meals: { date: string; slot: string; recipeId?: string; newRecipe?: number; leftoverOf?: number }[]
}
export type PlanRevision = { feedback: string; summary: string; createdAt: string }
export type Profile = {
  lowCarb: boolean; includeLunch: boolean; includeBreakfast: boolean
  storeBrandByDefault: boolean; dislikes: string[]; appliances: string[]; notes?: string | null
  salesAdUrl?: string | null; pantryStaples: string[]
  dinnerTime: string // "18:00:00", which reminders count back from
  carbGoal: number | null   // the most grams a day per person. 0 takes it away
}
export type Reminders = { start: 'Off' | 'SlowDinners' | 'EveryDinner'; minutesEarly: number; takeOut: boolean; takeOutTime: string; planDay: string | null; planTime: string }
// `isOfDrinkingAge`: 21 or older, so wine, beer and cocktails can be suggested for a table they sit at.
export type Drinks = { isOfDrinkingAge: boolean; drinkNotes: string }
export type Member = Drinks & {
  id: string; name: string; email?: string | null
  likes: string[]; dislikes: string[]; dietaryRestrictions: string[]; awayDays: string[]
  signInEmail: string | null; invitedUntil: string | null // neither: can't sign in, and no open invitation
}
// A household as the master admin sees it, whoever is in it.
export type ManagedMember = {
  id: string; name: string; accountId: string | null; signInEmail: string | null; isMasterAdmin: boolean; invitedUntil: string | null
}
export type ManagedHousehold = { id: string; name: string; subdomain: string; outOfUseSince: string | null; members: ManagedMember[] }
/** An account as the master admin sees it, also one in no household. */
export type Account = { id: string; photo: string | null; isMasterAdmin: boolean; households: { id: string; name: string; outOfUseSince: string | null }[] }
export type ListedAccount = Account & { email: string; firstName: string | null; lastName: string | null }
/** What somebody changes under Your Profile. `drinks` and `food` are on their card in one household. Null: no household, so no card. */
export type PersonProfile = { firstName: string | null; lastName: string | null; email: string | null; drinks: Drinks | null; food: Preferences | null }
/** One row that changed, with only the columns that are different. Without `before` it is new, and without `after` it is gone. */
export type LogChange = { id: string; table: string; name: string | null; before: Record<string, unknown> | null; after: Record<string, unknown> | null }
/** `actor` is the real person. `account`: whose account it was done as, or done to when there is no session. */
export type LogEntry = {
  id: string; at: string; actor: string | null; account: string | null; sessionId: string | null; sessionEndsAt: string | null
  household: string | null; what: string; refused: boolean; fromBackup: string | null; changes: LogChange[]; moreChanges: number
}
/** The secret of a link that is sent to a person. `linkToSend` says where the link starts. */
export type InvitationLink = { token: string; expiresAt: string; lanHost: string | null; remoteAddress: string | null }
export type Invitation = { household: string; member: string; alreadyMember: boolean }
// Left out, the 21+ box and the drink notes stay as they are.
export type MemberInput = Partial<Drinks> & { name: string; email?: string | null; likes: string[]; dislikes: string[]; dietaryRestrictions: string[] }
export type Preferences = { likes: string[]; dislikes: string[]; dietaryRestrictions: string[] }
// Somebody who comes for dinner. `ownProfile`: what their own account says, which then counts instead of what was typed in here.
export type Guest = Preferences & Drinks & {
  id: string; name: string; ownProfile: (Preferences & Drinks) | null; connected: boolean
  dinners: string[]; invitedUntil: string | null // dinners: from today on
}
export type GuestInput = Preferences & Partial<Drinks> & { name: string }
export type GuestsAtDinner = { date: string; names: string[] }
export type GuestOf = { id: string; household: string }
// What a guest sees with their link. `connectedToYou`: the account that is signed in here is the one they connected.
export type GuestInvitation = Preferences & Drinks & {
  household: string; name: string; dinners: string[]; ownProfile: (Preferences & Drinks) | null; connected: boolean; connectedToYou: boolean
}
// Something in the home bar: a bottle, a mixer, a garnish.
export type BarShelf = 'Spirits' | 'Liqueurs' | 'Wine' | 'Beer' | 'Mixers' | 'Garnishes' | 'Other'
export type BarItem = { id: string; name: string; shelf: BarShelf }
export type DrinkKind = 'Wine' | 'Beer' | 'Cocktail' | 'AlcoholFree'
// `from`: what in the bar it comes from, when that has another name.
export type DrinkIngredient = { name: string; onHand: boolean; from?: string | null }
export type SuggestedDrink = { kind: DrinkKind; name: string; why: string; ingredients: DrinkIngredient[]; method?: string | null; onHand: number; missing: number }
// No drink is in two groups. `alcoholFreeOnly`: nobody at the table has the 21+ box ticked.
export type DrinkSuggestions = {
  table: { name: string; isOfDrinkingAge: boolean; isGuest: boolean }[]; alcoholFreeOnly: boolean; barIsEmpty: boolean
  bestMatch: SuggestedDrink[]; fromYourBar: SuggestedDrink[]; oneOrTwoAway: SuggestedDrink[]
}
// A drink the household keeps with a recipe.
export type DrinkPairing = { id: string; kind: DrinkKind; name: string; why: string; ingredients: string[]; method?: string | null }
// A backup in Backblaze. `fromHere`: made by this copy of the app, not by another one that uses the same bucket.
export type StoredBackup = { name: string; madeAt: string; bytes: number; fromHere: boolean }
export type Backblaze = { isSetUp: boolean; missing: string[]; bucket: string; problem: string | null; backups: StoredBackup[] }
export type BackupSummary = { madeAt: string; households: string[]; recipes: number; weeks: number }
export type ApplianceItem = { id: string; name: string }
// Someone in the household, for the person who is signed in. `claimedBy` is getting the item, `gotBy` has it in the cart.
export type Shopper = { name: string; you: boolean }
export type ShoppingItem = {
  id: string; name: string; amount?: string | null; storeBrand: boolean; alreadyHave: boolean
  fromShortcut: boolean; forADrink: boolean   // sent by voice or camera, or from Pair a Drink: it stays on the lists until somebody has it
  claimedBy?: Shopper | null; gotBy?: Shopper | null; removedBy?: Shopper | null
  atHome?: string | null   // how much of it there is to use up, such as "2 lb" or "some"
  moved?: { category: string | null; store: string | null } | null   // where somebody moved it to, for every list
  aisle?: { name: string; label: string; order: number } | null      // where somebody found it in this store. `order` is among the store's aisles
}
export type ShoppingCategory = { category: string; items: ShoppingItem[] }
export type ShoppingStore = { store: string; categories: ShoppingCategory[] }
export type ShoppingItemFull = ShoppingItem & { id: string; category: string; store: string; alreadyHave: boolean }
// `readAt` tells which of two answers is the later one. `together`: more than one person can sign in to this household.
// `removed`: what somebody took off the list, and can put back. `stores`: where an item can be moved to.
export type ShoppingList = { listId: string; readAt: number; together: boolean; grouped: ShoppingStore[]; removed: ShoppingStore[]; stores: string[] }
// A store the household buys from. `categories`: what it buys there, which is everything else for the first one.
/** `departments` are all there are, in the order the household walks past them in this store. */
export type Store = { name: string; categories: string[]; onlyInBulk: boolean; departments: string[] }
/** What was spent on groceries. The latest month is last. `month` is its first day, and `total` is null when nobody said what it cost. */
// `budget` is for a month, and `left` what is left of it this month: below zero when they spent more.
export type Spending = { stores: string[]; months: SpendingMonth[]; budget: number | null; left: number | null }
export type SpendingMonth = { month: string; total: number; byStore: { store: string; total: number }[]; purchases: Purchase[] }
export type Purchase = { id: string; date: string; store: string; total: number | null; items: number }
export type PurchasedItem = { id: string; name: string; amount: string | null; price: number | null }
/** What the household buys again and again. `nextWeek` is the Monday of the next week whose list has it. */
export type RegularItem = { id: string; name: string; amount: string | null; store: string | null; everyWeeks: number; nextWeek: string }
/** What they added to the grocery list by hand this many weeks in a row, so it could be a regular item. */
export type SuggestedItem = { name: string; weeks: number }
export type OrderDecision = { itemName: string; store: string; choseStoreBrand: boolean; price?: number | null; reason: string }
export type OrderRun = { runId: string; status: string; startedAt: string; finishedAt?: string | null; summary?: string | null; decisions: OrderDecision[] }

const accountPath = (id: string, household?: string) => `/admin/accounts/${id}${household ? `/households/${household}` : ''}`
/** As the server takes it. What is null is left out, and stays as it is. */
const inOneRow = ({ drinks, food, ...account }: PersonProfile) => ({ ...account, ...drinks, ...food })

export const api = {
  myTenants: () => http<Tenant[]>('/my-tenants', { signal: AbortSignal.timeout(10_000) }),   // with a weak signal, no answer comes at all
  currentPlan: () => http<Plan | undefined>('/plans/current'),
  planByWeek: (weekStart: string) => http<Plan | undefined>(`/plans/week/${weekStart}`),
  plan: (id: string) => http<Plan>(`/plans/${id}`),
  recipes: (f: RecipeFilters = {}) => {
    const p = new URLSearchParams()
    if (f.query) p.set('query', f.query)
    if (f.tag) p.set('tag', f.tag)
    if (f.protein) p.set('protein', f.protein)
    if (f.maxMinutes) p.set('maxMinutes', String(f.maxMinutes))
    if (f.cookedFrom) p.set('cookedFrom', f.cookedFrom)
    if (f.cookedTo) p.set('cookedTo', f.cookedTo)
    if (f.favoritedBy) p.set('favoritedBy', f.favoritedBy)
    if (f.useUp) p.set('useUp', 'true')
    return http<RecipeSummary[]>(`/recipes?${p.toString()}`)
  },
  recipeProteins: () => http<string[]>('/recipes/proteins'),
  recipeTags: () => http<string[]>('/recipes/tags'),
  myFavorites: () => http<string[]>('/recipes/favorites'),
  toggleFavorite: (id: string) => http<{ favorited: boolean }>(`/recipes/${id}/favorite`, { method: 'POST' }),
  // Fill in missing prep/cook times + photos from recipes' source pages. One batch per call; pass `next` back as `after`.
  enrichRecipes: (after: string | null = null) =>
    http<EnrichResult>(`/recipes/enrich-images${after ? `?after=${after}` : ''}`, { method: 'POST' }),
  deleteImagelessRecipes: (force = false) =>
    http<{ deleted: number; skippedInUse: number; plansDeleted: number }>(`/recipes/without-image${force ? '?force=true' : ''}`, { method: 'DELETE' }),
  createManualPlan: (weekStart: string, entries: ManualEntry[]) =>
    http<{ planId: string }>('/plans/manual', { method: 'POST', body: JSON.stringify({ weekStart, entries }) }),
  useUp: () => http<UseUpItem[]>('/use-up'),
  // Both answer with the list as it is afterwards. A 400 says why.
  addUseUp: async (name: string, amount: string, useBy: string) => explained<UseUpItem[]>(await send('/api/use-up',
    { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ name, amount, useBy: useBy || null }) })),
  removeUseUp: (id: string) => http<UseUpItem[]>(`/use-up/${id}`, { method: 'DELETE' }),
  earlierWeeks: (before: string) => http<EarlierWeek[]>(`/plans/earlier?before=${before}`),
  repeatWeek: (planId: string, weekStart: string) =>
    http<{ planId: string }>(`/plans/${planId}/repeat`, { method: 'POST', body: JSON.stringify({ weekStart }) }),
  ownPlan: (week: string) => http<OwnPlan | undefined>(`/own-plans/${week}`),
  // Both say why not.
  readOwnPlan: async (week: string, text: string) => {
    const res = await send(`/api/own-plans/${week}`, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ text }) })
    if (!res.ok) await explained(res)
  },
  saveOwnPlan: async (week: string, agreed: OwnWeek) => explained<{ planId: string }>(await send(`/api/own-plans/${week}/save`,
    { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(agreed) })),
  forgetOwnPlan: (week: string) => http(`/own-plans/${week}`, { method: 'DELETE' }),
  recipe: (id: string) => http<Recipe>(`/recipes/${id}`),
  importRecipe: (url: string) => http<RecipeImport>('/recipes/import', { method: 'POST', body: JSON.stringify({ url }) }),
  addRecipe: (r: RecipeInput) => http<{ id: string }>('/recipes', { method: 'POST', body: JSON.stringify(r) }),
  updateRecipe: (id: string, r: RecipeInput) => http<{ id: string }>(`/recipes/${id}`, { method: 'PUT', body: JSON.stringify(r) }),
  setRecipePhoto: async (id: string, jpeg: Blob) =>
    explained<{ photoUrl: string }>(await send(`/api/recipes/${id}/photo`, { method: 'PUT', headers: { 'Content-Type': 'image/jpeg' }, body: jpeg })),
  removeRecipePhoto: (id: string) => http(`/recipes/${id}/photo`, { method: 'DELETE' }),
  recipeMeals: (id: string) => http<RecipeMeal[]>(`/recipes/${id}/meals`),
  deleteRecipe: (id: string, removeMeals: boolean) => http(`/recipes/${id}?removeMeals=${removeMeals}`, { method: 'DELETE' }),
  recipeJsonLd: (id: string) => http<object>(`/recipes/${id}/jsonld`),
  cookedDays: (id: string) => http<string[]>(`/recipes/${id}/cooked`),
  sayCooked: (id: string, date: string, cooked: boolean) =>
    http<string[]>(`/recipes/${id}/cooked/${date}`, { method: 'PUT', body: JSON.stringify({ cooked }) }),
  planNutrition: (planId: string) => http<WeekNutrition>(`/plans/${planId}/nutrition`),
  howWasIt: (from: string, to: string) => http<DinnerToRate[]>(`/how-was-it?from=${from}&to=${to}`),
  opinions: (recipeId: string) => http<Opinion[]>(`/recipes/${recipeId}/opinions`),
  sayHowItWas: (recipeId: string, whose: string, verdict: Verdict | null) =>   // 'mine' or a member's id
    http(`/recipes/${recipeId}/opinions/${whose}`, { method: 'PUT', body: JSON.stringify({ verdict }) }),
  foodWarnings: (from: string, to: string) => http<FoodWarnings>(`/food-warnings?from=${from}&to=${to}`),
  mealBatch: (mealId: string) => http<MealBatch>(`/meals/${mealId}/batch`),
  calendars: () => http<Calendars>('/calendars'),
  addCalendar: async (name: string, address: string) => explained(await send('/api/calendars',
    { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ name, address }) })),
  removeCalendar: (id: string) => http(`/calendars/${id}`, { method: 'DELETE' }),
  kitchenLink: () => http<KitchenLink>('/kitchen-link'),
  createKitchenLink: () => http<KitchenLink>('/kitchen-link', { method: 'POST' }),   // also replaces an existing link
  deleteKitchenLink: () => http('/kitchen-link', { method: 'DELETE' }),
  claudeKey: () => http<ClaudeKey>('/claude-key'),
  createClaudeKey: () => http<ClaudeKey>('/claude-key', { method: 'POST' }),   // also replaces an existing key
  deleteClaudeKey: () => http('/claude-key', { method: 'DELETE' }),
  reminders: () => http<Reminders & { dinnerTime: string }>('/reminders'),
  saveReminders: (r: Reminders) => http<void>('/reminders', { method: 'PUT', body: JSON.stringify(r) }),
  notificationKey: () => http<{ publicKey: string }>('/notifications/key'),
  addNotificationDevice: (device: { address: string; publicKey: string; secret: string; site: string }) =>
    http<{ id: string }>('/notifications/devices', { method: 'POST', body: JSON.stringify(device) }),
  notificationDevice: (id: string) => http<{ id: string }>(`/notifications/devices/${id}`),
  testNotification: async (id: string) => explained<void>(await send(`/api/notifications/devices/${id}/test`, { method: 'POST' })),   // 502 says why not
  generate: (weekStart?: string, instructions?: string) =>
    http<{ generating: boolean; weekStart: string }>('/plans/generate', { method: 'POST', body: JSON.stringify({ weekStart, instructions }) }),
  generationStatus: () => http<{ generating: boolean; weekStart: string | null; progress: string[]; failed: boolean }>('/plans/generation-status'),
  refine: (planId: string, feedback: string) => http(`/plans/${planId}/refine`, { method: 'POST', body: JSON.stringify({ feedback }) }),
  planRevisions: (planId: string) => http<PlanRevision[]>(`/plans/${planId}/revisions`),
  deletePlan: (planId: string) => http(`/plans/${planId}`, { method: 'DELETE' }),
  markDiningOut: (planId: string, date: string, diningOut: boolean) =>
    http(`/plans/${planId}/dining-out`, { method: 'POST', body: JSON.stringify({ date, diningOut }) }),
  addSuggestion: (planId: string, body: Record<string, unknown>) =>
    http(`/plans/${planId}/suggestions`, { method: 'POST', body: JSON.stringify(body) }),
  swapEntry: (planId: string, entryId: string, recipeId: string) =>
    http(`/plans/${planId}/entries/${entryId}/recipe`, { method: 'PUT', body: JSON.stringify({ recipeId }) }),
  mealDays: (planId: string, entryId: string) => http<MealDays>(`/plans/${planId}/entries/${entryId}/days`),
  moveMeal: (planId: string, entryId: string, date: string) =>
    http(`/plans/${planId}/entries/${entryId}/day`, { method: 'PUT', body: JSON.stringify({ date }) }),
  addMeal: (planId: string, meal: { date: string; slot: string; recipeId: string; isLeftover: boolean }) =>
    http(`/plans/${planId}/entries`, { method: 'POST', body: JSON.stringify(meal) }),
  removeMeal: (planId: string, entryId: string) => http(`/plans/${planId}/entries/${entryId}`, { method: 'DELETE' }),
  shoppingList: (planId: string, rebuild = false) => http<ShoppingList>(`/plans/${planId}/shopping-list${rebuild ? '?rebuild=true' : ''}`),
  // Server-rendered PDFs (QuestPDF). Each sets its own download filename via Content-Disposition.
  planPdf: (planId: string) => download(`/plans/${planId}/pdf`, 'meal-plan.pdf'),
  menuPdf: (planId: string) => download(`/plans/${planId}/menu-pdf`, 'menu.pdf'),
  groceryPdf: (planId: string, byAisle: boolean) => download(`/plans/${planId}/shopping-list/pdf${byAisle ? '?by=aisle' : ''}`, 'grocery-list.pdf'),
  recipePdf: (recipeId: string) => download(`/recipes/${recipeId}/pdf`, 'recipe.pdf'),
  setHave: (planId: string, lineId: string, alreadyHave: boolean) =>
    http(`/plans/${planId}/shopping-list/have`, { method: 'PUT', body: JSON.stringify({ lineId, alreadyHave }), signal: AbortSignal.timeout(10_000) }),
  // Shopping together. Both answer with the list as it is afterwards, because somebody else may have been first.
  setGot: (planId: string, lineId: string, got: boolean) =>
    http<ShoppingList>(`/plans/${planId}/shopping-list/got`, { method: 'PUT', body: JSON.stringify({ lineId, got }), signal: AbortSignal.timeout(10_000) }),
  setClaims: (planId: string, lineIds: string[], claimed: boolean, takeOver: boolean) =>
    http<ShoppingList>(`/plans/${planId}/shopping-list/claims`, { method: 'PUT', body: JSON.stringify({ lineIds, claimed, takeOver }), signal: AbortSignal.timeout(10_000) }),
  setRemoved: (planId: string, lineId: string, removed: boolean) =>
    http<ShoppingList>(`/plans/${planId}/shopping-list/removed`, { method: 'PUT', body: JSON.stringify({ lineId, removed }), signal: AbortSignal.timeout(10_000) }),
  // From now on it is there on every list. What is null is up to the app again.
  moveItem: (planId: string, lineId: string, category: string | null, store: string | null) =>
    http<ShoppingList>(`/plans/${planId}/shopping-list/moved`, { method: 'PUT', body: JSON.stringify({ lineId, category, store }) }),
  // The same goes for its aisle in the store that it is bought in. An empty one is forgotten.
  setAisles: (planId: string, items: { lineId: string; aisle: string }[]) =>
    http<ShoppingList>(`/plans/${planId}/shopping-list/aisles`, { method: 'PUT', body: JSON.stringify({ items }), signal: AbortSignal.timeout(10_000) }),
  stores: () => http<Store[]>('/stores'),
  saveStores: async (stores: (Store & { was: string | null })[]) => explained<Store[]>(await send('/api/stores', { method: 'PUT', headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ stores: stores.map(({ name, was, categories, onlyInBulk, departments }) => ({ name, was, categories, onlyInBulk, departments })) }) })),
  watchShoppingList: (planId: string, signal: AbortSignal) => events(`/plans/${planId}/shopping-list/live`, signal),
  startOrder: (planId: string) => http<{ runId: string }>(`/plans/${planId}/order`, { method: 'POST' }),
  orderRun: (planId: string) => http<OrderRun | undefined>(`/plans/${planId}/order`),
  submitReview: (planId: string) => http(`/plans/${planId}/submit-review`, { method: 'POST' }),
  finalize: (planId: string) => http(`/plans/${planId}/finalize`, { method: 'POST' }),
  getProfile: () => http<Profile>('/profile'),
  saveProfile: (p: Profile) => http<Profile>('/profile', { method: 'PUT', body: JSON.stringify(p) }),
  members: () => http<Member[]>('/members'),
  addMember: (m: MemberInput) => http('/members', { method: 'POST', body: JSON.stringify(m) }),
  updateMember: (id: string, m: MemberInput) => http(`/members/${id}`, { method: 'PUT', body: JSON.stringify(m) }),
  deleteMember: (id: string) => http(`/members/${id}`, { method: 'DELETE' }),
  invite: (id: string) => http<InvitationLink>(`/members/${id}/invitation`, { method: 'POST' }), // also replaces an earlier link
  cancelInvitation: (id: string) => http(`/members/${id}/invitation`, { method: 'DELETE' }),
  // For somebody who forgot their password. Only a master admin can make one.
  makePasswordLink: async (email: string) => explained<InvitationLink>(await send('/api/password-links',
    { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ email }) })),
  openPasswordLink: (token: string) => forAnyone<{ email: string }>('/password-links/open', 'POST', { token }),
  openInvitation: (token: string) => http<Invitation>('/invitations/open', { method: 'POST', body: JSON.stringify({ token }) }),
  acceptInvitation: (token: string) => http<{ subdomain: string }>('/invitations/accept', { method: 'POST', body: JSON.stringify({ token }) }),
  guests: () => http<Guest[]>('/guests'),
  guestsAtDinner: (from: string, to: string) => http<GuestsAtDinner[]>(`/guests/at-dinner?from=${from}&to=${to}`),
  addGuest: (g: GuestInput) => http<{ id: string }>('/guests', { method: 'POST', body: JSON.stringify(g) }),
  updateGuest: (id: string, g: GuestInput) => http(`/guests/${id}`, { method: 'PUT', body: JSON.stringify(g) }),
  deleteGuest: (id: string) => http(`/guests/${id}`, { method: 'DELETE' }),
  addGuestDinner: (id: string, date: string) => http(`/guests/${id}/dinners`, { method: 'POST', body: JSON.stringify({ date }) }),
  removeGuestDinner: (id: string, date: string) => http(`/guests/${id}/dinners/${date}`, { method: 'DELETE' }),
  makeGuestLink: (id: string) => http<InvitationLink>(`/guests/${id}/link`, { method: 'POST' }), // also replaces an earlier link
  cancelGuestLink: (id: string) => http(`/guests/${id}/link`, { method: 'DELETE' }),
  // With a guest's link. The first two need no sign-in.
  openGuestLink: (token: string) => forAnyone<GuestInvitation>('/guest-link/open', 'POST', { token }),
  saveGuestPreferences: (token: string, p: Preferences & Partial<Drinks>) => forAnyone<GuestInvitation>('/guest-link/preferences', 'PUT', { token, ...p }),
  connectGuestAccount: (token: string) => http<GuestInvitation>('/guest-link/connect', { method: 'POST', body: JSON.stringify({ token }) }),
  // The households that use the signed-in person's own profile, as their guest's. This needs no link.
  guestOf: () => http<GuestOf[]>('/me/guest-of'),
  stopBeingGuestOf: (id: string) => http(`/me/guest-of/${id}`, { method: 'DELETE' }),
  disconnectGuestAccount: (token: string) => http<GuestInvitation>('/guest-link/disconnect', { method: 'POST', body: JSON.stringify({ token }) }),
  bar: () => http<BarItem[]>('/bar'),
  // One thing or a pasted list. What is there already is not added twice.
  regularItems: () => http<RegularItem[]>('/regular-items'),
  addRegularItems: async (text: string) => explained<{ added: number; alreadyThere: number }>(await send('/api/regular-items',
    { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ text }) })),
  saveRegularItem: async ({ id, ...item }: RegularItem) => explained<void>(await send(`/api/regular-items/${id}`,
    { method: 'PUT', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(item) })),
  removeRegularItem: (id: string) => http(`/regular-items/${id}`, { method: 'DELETE' }),
  suggestedItems: () => http<SuggestedItem[]>('/regular-items/suggested'),
  // Yes makes it a regular item. After a no, the app doesn't offer it again.
  answerSuggestedItem: async (name: string, add: boolean) => explained<{ nextWeek: string | null }>(await send('/api/regular-items/suggested',
    { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ name, add }) })),
  spending: () => http<Spending>('/spending'),
  addPurchase: async (purchase: { store: string; total: number; date: string }) => explained<void>(await send('/api/spending',
    { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(purchase) })),
  saveBudget: async (budget: number | null) => explained<void>(await send('/api/spending/budget',
    { method: 'PUT', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ budget }) })),
  purchasedItems: (id: string) => http<PurchasedItem[]>(`/spending/${id}`),
  removePurchase: (id: string) => http(`/spending/${id}`, { method: 'DELETE' }),
  addToBar: async (text: string) => explained<{ added: number; alreadyThere: number }>(await send('/api/bar',
    { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ text }) })),
  moveBarItem: (id: string, shelf: BarShelf) => http(`/bar/${id}`, { method: 'PUT', body: JSON.stringify({ shelf }) }),
  removeBarItem: (id: string) => http(`/bar/${id}`, { method: 'DELETE' }),
  pairings: (recipeId: string) => http<DrinkPairing[]>(`/recipes/${recipeId}/pairings`),
  // Asks the AI, so it takes a while. `mealId`: the planned meal, which says who is at the table. `seen`: the drinks that
  // were suggested before, to get others. 502 when the AI can't.
  suggestPairings: async (recipeId: string, mealId: string | null, seen: string[], signal: AbortSignal) => explained<DrinkSuggestions>(await send(`/api/recipes/${recipeId}/pairings/suggest`,
    { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ mealId, seen }), signal })),
  keepPairing: (recipeId: string, d: SuggestedDrink) => http<{ id: string }>(`/recipes/${recipeId}/pairings`,
    { method: 'POST', body: JSON.stringify({ kind: d.kind, name: d.name, why: d.why, ingredients: d.ingredients.map((i) => i.name), method: d.method }) }),
  removePairing: (id: string) => http(`/pairings/${id}`, { method: 'DELETE' }),
  // What a drink still takes, for a grocery list. `weekStart`: the week whose list has them now, which is the planned meal's.
  // Null: they wait for the next list, because there is no such meal or its week is over.
  shopForDrink: (names: string[], mealId: string | null) => http<{ added: number; weekStart: string | null }>('/bar/shopping',
    { method: 'POST', body: JSON.stringify({ names, mealId }) }),
  addAway: (id: string, date: string) => http(`/members/${id}/away`, { method: 'POST', body: JSON.stringify({ date }) }),
  removeAway: (id: string, date: string) => http(`/members/${id}/away/${date}`, { method: 'DELETE' }),
  me: () => http<PersonProfile & { tenantId: string | null; authenticated: boolean; photo: string | null; isAdmin: boolean; outOfUse: string[] }>('/me', { signal: AbortSignal.timeout(10_000) }),
  updateMe: (p: PersonProfile) => http<PersonProfile>('/me', { method: 'PUT', body: JSON.stringify(inOneRow(p)) }),
  savePhoto: (dataUrl: string | null) => http('/me/photo', { method: 'PUT', body: JSON.stringify({ photo: dataUrl }) }),
  appliances: () => http<ApplianceItem[]>('/appliances'),
  addAppliance: (name: string) => http('/appliances', { method: 'POST', body: JSON.stringify({ name }) }),
  deleteAppliance: (id: string) => http(`/appliances/${id}`, { method: 'DELETE' }),
  // Every household, for the master admin.
  households: () => http<ManagedHousehold[]>('/admin/households'),
  addHousehold: async (name: string, member: string) => explained<InvitationLink>(await sendJson('POST', '/admin/households', { name, member })),
  renameHousehold: async (id: string, name: string) => explained<void>(await sendJson('PUT', `/admin/households/${id}`, { name })),
  useHousehold: async (id: string, inUse: boolean) => explained<void>(await send(`/api/admin/households/${id}/out-of-use`, { method: inUse ? 'DELETE' : 'PUT' })),
  addHouseholdMember: async (id: string, name: string) => explained<{ id: string }>(await sendJson('POST', `/admin/households/${id}/members`, { name })),
  removeHouseholdMember: (id: string, member: string) => http(`/admin/households/${id}/members/${member}`, { method: 'DELETE' }),
  inviteHouseholdMember: async (id: string, member: string) =>   // also replaces an earlier link
    explained<InvitationLink>(await send(`/api/admin/households/${id}/members/${member}/invitation`, { method: 'POST' })),
  cancelHouseholdInvitation: (id: string, member: string) => http(`/admin/households/${id}/members/${member}/invitation`, { method: 'DELETE' }),
  // The same as `me` and what goes with it, of any account. Without a household it is only about the account itself.
  accounts: () => http<ListedAccount[]>('/admin/accounts'),
  account: (id: string, household?: string) => http<Account & { profile: PersonProfile }>(accountPath(id, household)),
  updateAccount: (id: string, household: string | undefined, p: PersonProfile) =>
    http<PersonProfile>(accountPath(id, household), { method: 'PUT', body: JSON.stringify(inOneRow(p)) }),
  saveAccountPhoto: (id: string, dataUrl: string | null) =>
    http(`${accountPath(id)}/photo`, dataUrl ? { method: 'PUT', body: JSON.stringify({ photo: dataUrl }) } : { method: 'DELETE' }),
  accountReminders: (id: string, household: string) => http<Reminders & { dinnerTime: string }>(`${accountPath(id, household)}/reminders`),
  saveAccountReminders: (id: string, household: string, r: Reminders) =>
    http<void>(`${accountPath(id, household)}/reminders`, { method: 'PUT', body: JSON.stringify(r) }),
  signInAs: async (account: string) => explained<{ session: string; email: string; name: string; expiresIn: number }>(
    await send(`/api/admin/accounts/${account}/sign-in-as`, { method: 'POST' })),
  log: (about: string, before?: string) => http<{ entries: LogEntry[]; hasMore: boolean }>(
    `/admin/log?${new URLSearchParams({ about, ...(before && { before }) })}`),
  // Backups of everything, for the master admin. A restore replaces it all, sign-ins included.
  downloadBackup: () => download('/backups/download', 'palm-and-pine.zip'),
  checkBackupFile: (file: File) => upload<BackupSummary>('/backups/file/check', file),
  // Unless told not to, both first save what is there now in Backblaze, and answer 502 when that isn't possible.
  restoreBackupFile: (file: File, saveFirst: boolean) => upload<BackupSummary>(`/backups/file/restore?saveFirst=${saveFirst}`, file),
  backblaze: () => http<Backblaze>('/backups'),
  backUpNow: async () => explained<StoredBackup>(await send('/api/backups', { method: 'POST' })),
  checkStoredBackup: async (name: string) => explained<BackupSummary>(await send(`/api/backups/${name}`)),
  downloadStoredBackup: (name: string) => download(`/backups/${name}/download`, 'palm-and-pine.zip'),
  restoreStoredBackup: async (name: string, saveFirst: boolean) =>
    explained<BackupSummary>(await send(`/api/backups/${name}/restore?saveFirst=${saveFirst}`, { method: 'POST' })),
}
