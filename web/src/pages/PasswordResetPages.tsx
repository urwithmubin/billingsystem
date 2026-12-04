import { useState, type FormEvent } from 'react'
import { Link, useLocation, useSearchParams } from 'react-router-dom'
import { anonymous, ApiError } from '../lib/api'
import { Alert, Button, Field, Input, fieldErrors } from '../components/ui'
import { AuthCard } from './LoginPage'

export function ForgotPasswordPage() {
  const initial = (useLocation().state as { tenantCode?: string; email?: string } | null) ?? {}
  const [form, setForm] = useState({ tenantCode: initial.tenantCode ?? '', email: initial.email ?? '' })
  const [sent, setSent] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)

  async function submit(e: FormEvent) {
    e.preventDefault()
    setBusy(true)
    setError(null)
    try {
      await anonymous('/auth/forgot-password', form)
      setSent(true)
    } catch (err) {
      setError(err instanceof ApiError && err.status === 429 ? 'Too many attempts. Wait a minute and try again.' : 'Could not send the e-mail. Try again.')
    } finally {
      setBusy(false)
    }
  }

  if (sent) {
    return (
      <AuthCard title="Check your e-mail" onSubmit={(e) => e.preventDefault()}>
        <p className="text-sm text-slate-600">
          If an account exists for <strong>{form.email}</strong> in <strong>{form.tenantCode.toUpperCase()}</strong>, we have sent a link to reset the password.
          It works once and expires in 30 minutes.
        </p>
        <Link to="/login" className="block text-center text-sm text-brand-700 hover:underline">Back to sign in</Link>
      </AuthCard>
    )
  }

  return (
    <AuthCard title="Forgot password" subtitle="We will e-mail you a link to choose a new one." onSubmit={submit}>
      {error && <Alert>{error}</Alert>}
      <Field label="Organization code">
        <Input value={form.tenantCode} onChange={(e) => setForm({ ...form, tenantCode: e.target.value })} required autoFocus={!form.tenantCode} />
      </Field>
      <Field label="Email">
        <Input type="email" value={form.email} onChange={(e) => setForm({ ...form, email: e.target.value })} required autoFocus={!!form.tenantCode} />
      </Field>
      <Button type="submit" className="w-full" disabled={busy}>{busy ? 'Sending…' : 'Send reset link'}</Button>
      <Link to="/login" className="block text-center text-sm text-slate-500 hover:underline">Back to sign in</Link>
    </AuthCard>
  )
}

export function ResetPasswordPage() {
  const [params] = useSearchParams()
  const token = params.get('token') ?? ''
  const [password, setPassword] = useState('')
  const [confirm, setConfirm] = useState('')
  const [done, setDone] = useState(false)
  const [problem, setProblem] = useState<ApiError | null>(null)
  const [busy, setBusy] = useState(false)

  async function submit(e: FormEvent) {
    e.preventDefault()
    if (password !== confirm) return
    setBusy(true)
    setProblem(null)
    try {
      await anonymous('/auth/reset-password', { token, newPassword: password })
      setDone(true)
    } catch (err) {
      setProblem(err instanceof ApiError ? err : new ApiError(0, { title: 'Something went wrong. Try again.' }))
    } finally {
      setBusy(false)
    }
  }

  if (done) {
    return (
      <AuthCard title="Password changed" onSubmit={(e) => e.preventDefault()}>
        <p className="text-sm text-slate-600">Your new password is set and you have been signed out everywhere else.</p>
        <Link to="/login" className="block text-center text-sm font-medium text-brand-700 hover:underline">Sign in</Link>
      </AuthCard>
    )
  }

  const errors = problem?.problem.errors
  return (
    <AuthCard title="Choose a new password" subtitle="At least 10 characters, with letters and digits." onSubmit={submit}>
      {problem && !errors && <Alert>{problem.message} <Link to="/forgot-password" className="underline">Get a new link</Link></Alert>}
      {!token && <Alert>This link is incomplete. Open the link from the e-mail again.</Alert>}
      <Field label="New password" error={fieldErrors(errors, 'newPassword')}>
        <Input type="password" value={password} onChange={(e) => setPassword(e.target.value)} autoComplete="new-password" required autoFocus />
      </Field>
      <Field label="Repeat new password" error={confirm && confirm !== password ? ['Does not match.'] : undefined}>
        <Input type="password" value={confirm} onChange={(e) => setConfirm(e.target.value)} autoComplete="new-password" required />
      </Field>
      <Button type="submit" className="w-full" disabled={busy || !token}>{busy ? 'Saving…' : 'Set password'}</Button>
    </AuthCard>
  )
}
