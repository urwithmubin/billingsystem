// Thin fetch wrapper. The access token lives in memory; the refresh token is kept in localStorage for now.
// TODO(sprint 2): move the refresh token to an httpOnly, SameSite=Strict cookie.

export type User = {
  id: string
  email: string
  displayName: string
  isTenantAdmin: boolean
  tenantId: string
  tenantCode: string
  tenantName: string
  isPlatformAdmin?: boolean
}

type AuthResponse = {
  accessToken: string
  accessTokenExpiresAt: string
  refreshToken: string
  refreshTokenExpiresAt: string
  user: User
}

export type Problem = {
  title?: string
  detail?: string
  status?: number
  errors?: Record<string, string[]>
}

export class ApiError extends Error {
  readonly status: number
  readonly problem: Problem

  constructor(status: number, problem: Problem) {
    super(problem.title ?? `Request failed (${status})`)
    this.status = status
    this.problem = problem
  }
}

const REFRESH_KEY = 'billing.refreshToken'
let accessToken: string | null = null
let refreshing: Promise<User | null> | null = null
let onSignedOut: () => void = () => {}

export function setSignedOutHandler(handler: () => void) {
  onSignedOut = handler
}

function store(auth: AuthResponse) {
  accessToken = auth.accessToken
  localStorage.setItem(REFRESH_KEY, auth.refreshToken)
  return auth.user
}

async function send(path: string, init: RequestInit = {}) {
  const headers = new Headers(init.headers)
  if (typeof init.body === 'string') headers.set('Content-Type', 'application/json')
  if (accessToken) headers.set('Authorization', `Bearer ${accessToken}`)
  return fetch(`/api/v1${path}`, { ...init, headers })
}

async function parse<T>(response: Response): Promise<T> {
  if (response.status === 204) return undefined as T
  const body = await response.json().catch(() => ({}))
  if (!response.ok) throw new ApiError(response.status, body as Problem)
  return body as T
}

export type MfaChallenge = { mfaRequired: true; mfaToken: string }

/** Signs in, or returns a challenge when the account has two-factor sign-in on. */
export async function login(tenantCode: string, email: string, password: string): Promise<User | MfaChallenge> {
  const body = await parse<AuthResponse | MfaChallenge>(await send('/auth/login', { method: 'POST', body: JSON.stringify({ tenantCode, email, password }) }))
  return 'mfaRequired' in body ? body : store(body)
}

export async function loginMfa(mfaToken: string, code: string) {
  return store(await parse<AuthResponse>(await send('/auth/login/mfa', { method: 'POST', body: JSON.stringify({ mfaToken, code }) })))
}

/** Calls an endpoint that needs no session (forgot / reset password). */
export async function anonymous<T>(path: string, body: unknown): Promise<T> {
  return parse<T>(await send(path, { method: 'POST', body: JSON.stringify(body) }))
}

/** Restores a session from the stored refresh token. Concurrent callers share one refresh call. */
export function restoreSession(): Promise<User | null> {
  refreshing ??= (async () => {
    const refreshToken = localStorage.getItem(REFRESH_KEY)
    if (!refreshToken) return null
    const response = await send('/auth/refresh', { method: 'POST', body: JSON.stringify({ refreshToken }) })
    if (response.status === 401) {
      localStorage.removeItem(REFRESH_KEY)
      accessToken = null
      return null
    }
    if (!response.ok) return null // e.g. rate limited or offline: keep the refresh token and try again later
    return store(await response.json())
  })().finally(() => {
    refreshing = null
  })
  return refreshing
}

export async function logout() {
  const refreshToken = localStorage.getItem(REFRESH_KEY)
  localStorage.removeItem(REFRESH_KEY)
  accessToken = null
  if (refreshToken) await send('/auth/logout', { method: 'POST', body: JSON.stringify({ refreshToken }) }).catch(() => {})
}

/** Calls the API, refreshing the access token once on 401. */
export async function api<T>(path: string, init: RequestInit = {}): Promise<T> {
  let response = await send(path, init)
  if (response.status === 401 && (await restoreSession())) {
    response = await send(path, init)
  }
  if (response.status === 401) onSignedOut()
  return parse<T>(response)
}

/** Downloads a protected file (attachments, exports) as a blob. */
export async function apiBlob(path: string): Promise<Blob> {
  let response = await send(path)
  if (response.status === 401 && (await restoreSession())) response = await send(path)
  if (!response.ok) throw new ApiError(response.status, (await response.json().catch(() => ({}))) as Problem)
  return response.blob()
}

export const json = (body: unknown, method = 'POST'): RequestInit => ({ method, body: JSON.stringify(body) })
