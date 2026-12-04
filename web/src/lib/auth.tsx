import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from 'react'
import * as client from './api'

type AuthState = {
  user: client.User | null
  ready: boolean
  /** Resolves to a two-factor token when a code is still needed, otherwise null once signed in. */
  login: (tenantCode: string, email: string, password: string) => Promise<string | null>
  loginMfa: (mfaToken: string, code: string) => Promise<void>
  logout: () => Promise<void>
}

const AuthContext = createContext<AuthState | null>(null)

export function AuthProvider({ children }: { children: ReactNode }) {
  const [user, setUser] = useState<client.User | null>(null)
  const [ready, setReady] = useState(false)

  useEffect(() => {
    client.setSignedOutHandler(() => setUser(null))
    client.restoreSession().then(setUser).finally(() => setReady(true))
  }, [])

  const login = useCallback(async (tenantCode: string, email: string, password: string) => {
    const result = await client.login(tenantCode, email, password)
    if ('mfaRequired' in result) return result.mfaToken
    setUser(result)
    return null
  }, [])

  const loginMfa = useCallback(async (mfaToken: string, code: string) => {
    setUser(await client.loginMfa(mfaToken, code))
  }, [])

  const logout = useCallback(async () => {
    await client.logout()
    setUser(null)
  }, [])

  const value = useMemo(() => ({ user, ready, login, loginMfa, logout }), [user, ready, login, loginMfa, logout])
  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>
}

export function useAuth() {
  const context = useContext(AuthContext)
  if (!context) throw new Error('useAuth must be used inside AuthProvider')
  return context
}
