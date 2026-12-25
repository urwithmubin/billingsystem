import { useState, type FormEvent } from 'react'
import { Link, Navigate, useLocation } from 'react-router-dom'
import { ApiError } from '../lib/api'
import { useAuth } from '../lib/auth'
import { APP_NAME, Mark, TAGLINE } from '../components/Brand'
import { Alert, Button, Field, Input } from '../components/ui'

const modules = [
  ['Sales', 'Orders, invoices, receipts and credit notes'],
  ['Expenses and claims', 'Bills, travel, advances and reimbursements'],
  ['Store', 'Receipts, issues and stock value'],
  ['Projects', 'Budget against actual cost and profit'],
] as const

/** The frame of every signed-out page: the form, and beside it on wide screens what the platform covers. */
export function AuthCard({ title, subtitle, children, onSubmit }: { title: string; subtitle?: string; children: React.ReactNode; onSubmit: (e: FormEvent) => void }) {
  return (
    <div className="grid min-h-screen bg-surface lg:grid-cols-[minmax(0,1fr)_minmax(0,1fr)]">
      <main className="flex flex-col px-5 py-6 sm:px-10">
        <div className="flex items-center gap-2.5">
          <Mark />
          <div className="min-w-0">
            <p className="text-[15px] leading-5 font-semibold tracking-tight text-ink">{APP_NAME}</p>
            <p className="text-sm text-muted">{TAGLINE}</p>
          </div>
        </div>
        <form onSubmit={onSubmit} className="m-auto w-full max-w-sm space-y-5 py-10">
          <div>
            <h1 className="text-2xl font-semibold tracking-tight text-ink">{title}</h1>
            {subtitle && <p className="mt-1.5 text-sm text-muted">{subtitle}</p>}
          </div>
          {children}
        </form>
      </main>
      <aside className="hidden flex-col justify-center bg-sidebar-900 px-12 py-10 text-sidebar-text lg:flex xl:px-20">
        <div className="max-w-md">
          <p className="text-3xl leading-tight font-semibold tracking-tight text-balance text-white">Billing, stores, claims and project cost in one set of books.</p>
          <dl className="mt-10 divide-y divide-white/10 border-y border-white/10">
            {modules.map(([name, about]) => (
              <div key={name} className="grid grid-cols-[10rem_1fr] gap-4 py-3.5 text-sm">
                <dt className="font-medium text-white">{name}</dt>
                <dd className="text-sidebar-muted">{about}</dd>
              </div>
            ))}
          </dl>
        </div>
      </aside>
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
        <Button type="button" variant="ghost" className="w-full" onClick={() => { setMfaToken(null); setCode(''); setError(null) }}>Back</Button>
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
        <Link to="/forgot-password" state={{ tenantCode: form.tenantCode, email: form.email }} className="link">Forgot password?</Link>
      </p>
      <p className="border-t border-rule pt-4 text-center text-sm text-ink-2">
        New here? <Link to="/signup" className="link">Start a free trial</Link>
      </p>
    </AuthCard>
  )
}
