import { useState, type FormEvent } from 'react'
import { Link, Navigate, useLocation } from 'react-router-dom'
import { ApiError } from '../lib/api'
import { useAuth } from '../lib/auth'
import { Alert, Button, Field, Input } from '../components/ui'

export function AuthCard({ title, subtitle, children, onSubmit }: { title: string; subtitle?: string; children: React.ReactNode; onSubmit: (e: FormEvent) => void }) {
  return (
    <div className="flex min-h-screen items-center justify-center bg-brand-900 p-4">
      <form onSubmit={onSubmit} className="w-full max-w-sm space-y-4 rounded-xl bg-white p-6 shadow-xl sm:p-8">
        <div>
          <h1 className="text-xl font-semibold text-slate-900">{title}</h1>
          {subtitle && <p className="mt-1 text-sm text-slate-500">{subtitle}</p>}
        </div>
        {children}
      </form>
    </div>
  )
}

const message = (err: unknown, fallback: string) =>
  err instanceof ApiError && err.status === 429 ? 'Too many attempts. Wait a minute and try again.' : err instanceof Error ? err.message : fallback

export function LoginPage() {
  const { user, login, loginMfa } = useAuth()
  const location = useLocation()
  // A finished sign-up hands over the new organization code and e-mail.
  const handed = (location.state as { tenantCode?: string; email?: string } | null) ?? {}
  const [form, setForm] = useState({ tenantCode: handed.tenantCode ?? '', email: handed.email ?? '', password: '' })
  const [mfaToken, setMfaToken] = useState<string | null>(null)
  const [code, setCode] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)

  if (user) return <Navigate to={user.isPlatformAdmin ? '/' : (location.state as { from?: string } | null)?.from ?? '/'} replace />

  async function run(action: () => Promise<void>, fallback: string) {
    setBusy(true)
    setError(null)
    try {
      await action()
    } catch (err) {
      setError(message(err, fallback))
    } finally {
      setBusy(false)
    }
  }

  const submit = (e: FormEvent) => {
    e.preventDefault()
    return run(async () => setMfaToken(await login(form.tenantCode, form.email, form.password)), 'Sign-in failed.')
  }

  const submitCode = (e: FormEvent) => {
    e.preventDefault()
    return run(async () => {
      try {
        await loginMfa(mfaToken!, code)
      } catch (err) {
        setCode('')
        // An expired challenge means starting again with the password.
        if (err instanceof ApiError && err.problem.title?.startsWith('Sign-in timed out')) setMfaToken(null)
        throw err
      }
    }, 'Sign-in failed.')
  }

  const set = (key: keyof typeof form) => (e: React.ChangeEvent<HTMLInputElement>) => setForm({ ...form, [key]: e.target.value })

  if (mfaToken) {
    return (
      <AuthCard title="Two-step sign-in" subtitle="Enter the 6-digit code from your authenticator app, or one of your recovery codes." onSubmit={submitCode}>
        {error && <Alert>{error}</Alert>}
        <Field label="Code">
          <Input value={code} onChange={(e) => setCode(e.target.value)} autoComplete="one-time-code" inputMode="text" required autoFocus maxLength={12} />
        </Field>
        <Button type="submit" className="w-full" disabled={busy}>{busy ? 'Checking…' : 'Verify'}</Button>
        <button type="button" className="w-full text-sm text-slate-500 hover:underline" onClick={() => { setMfaToken(null); setCode(''); setError(null) }}>Back</button>
      </AuthCard>
    )
  }

  return (
    <AuthCard title="Sign in" subtitle="Business management and project cost platform" onSubmit={submit}>
      {error && <Alert>{error}</Alert>}
      <Field label="Organization code">
        <Input value={form.tenantCode} onChange={set('tenantCode')} autoComplete="organization" required autoFocus={!handed.tenantCode} />
      </Field>
      <Field label="Email">
        <Input type="email" value={form.email} onChange={set('email')} autoComplete="username" required />
      </Field>
      <Field label="Password">
        <Input type="password" value={form.password} onChange={set('password')} autoComplete="current-password" required autoFocus={!!handed.tenantCode} />
      </Field>
      <Button type="submit" className="w-full" disabled={busy}>{busy ? 'Signing in…' : 'Sign in'}</Button>
      <p className="text-center text-sm">
        <Link to="/forgot-password" state={{ tenantCode: form.tenantCode, email: form.email }} className="text-brand-700 hover:underline">Forgot password?</Link>
      </p>
      <p className="border-t border-slate-100 pt-4 text-center text-sm text-slate-600">
        New here? <Link to="/signup" className="font-medium text-brand-700 hover:underline">Start a free trial</Link>
      </p>
    </AuthCard>
  )
}
