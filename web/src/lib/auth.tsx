import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from 'react'
import * as client from './api'

type AuthState = {
  user: client.User | null
  ready: boolean
  login: (tenantCode: string, email: string, password: string) => Promise<void>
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
    setUser(await client.login(tenantCode, email, password))
  }, [])

  const logout = useCallback(async () => {
    await client.logout()
    setUser(null)
  }, [])

  const value = useMemo(() => ({ user, ready, login, logout }), [user, ready, login, logout])
  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>
}

export function useAuth() {
  const context = useContext(AuthContext)
  if (!context) throw new Error('useAuth must be used inside AuthProvider')
  return context
}
