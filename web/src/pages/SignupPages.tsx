import { useEffect, useRef, useState, type FormEvent } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { anonymous, ApiError, type Problem } from '../lib/api'
import { date } from '../lib/format'
import { Alert, Button, Field, Input, fieldErrors } from '../components/ui'
import { AuthCard } from './LoginPage'

type Completed = { tenantCode: string; tenantName: string; email: string; planName: string; trialEndsOn: string | null }

const blank = { companyName: '', code: '', adminName: '', email: '', password: '' }

/** Suggests an organization code from the company name: "Sunrise Consulting LLP" → "SUNRISE". */
const suggest = (name: string) => name.toUpperCase().replace(/[^A-Z0-9 ]/g, '').split(' ').filter(Boolean)[0]?.slice(0, 20) ?? ''

/** Self-service trial sign-up. The workspace is created only once the e-mail link is opened. */
export function SignupPage() {
  const [form, setForm] = useState(blank)
  const [codeTouched, setCodeTouched] = useState(false)
  const [problem, setProblem] = useState<Problem | null>(null)
  const [sent, setSent] = useState(false)
  const [busy, setBusy] = useState(false)
  const err = (f: string) => fieldErrors(problem?.errors, f)

  async function submit(e: FormEvent) {
    e.preventDefault()
    setBusy(true)
    setProblem(null)
    try {
      await anonymous('/auth/signup', form)
      setSent(true)
    } catch (ex) {
      setProblem(ex instanceof ApiError ? (ex.status === 429 ? { title: 'Too many attempts. Wait a minute and try again.' } : ex.problem) : { title: 'Could not sign up. Try again.' })
    } finally {
      setBusy(false)
    }
  }

  if (sent) {
    return (
      <AuthCard title="Check your e-mail" onSubmit={(e) => e.preventDefault()}>
        <p className="text-sm text-slate-600">
          We sent a link to <strong>{form.email}</strong>. Open it within 24 hours to create the <strong>{form.code.toUpperCase()}</strong> workspace.
          Nothing is set up until then.
        </p>
        <button type="button" className="w-full text-sm text-brand-700 hover:underline" onClick={() => setSent(false)}>Wrong address? Change it</button>
      </AuthCard>
    )
  }

  return (
    <AuthCard title="Start your free trial" subtitle="Every module, free for the trial period. No card needed." onSubmit={submit}>
      {problem && !problem.errors && <Alert>{problem.title}</Alert>}
      <Field label="Company name" error={err('companyName')}>
        <Input required autoFocus maxLength={200} autoComplete="organization" value={form.companyName}
          onChange={(e) => setForm({ ...form, companyName: e.target.value, code: codeTouched ? form.code : suggest(e.target.value) })} />
      </Field>
      <Field label="Organization code" hint="Short and unique. You and your team type it when signing in." error={err('code')}>
        <Input required maxLength={20} value={form.code} onChange={(e) => { setCodeTouched(true); setForm({ ...form, code: e.target.value.toUpperCase().replace(/\s/g, '') }) }} />
      </Field>
      <Field label="Your name" error={err('adminName')}>
        <Input required maxLength={100} autoComplete="name" value={form.adminName} onChange={(e) => setForm({ ...form, adminName: e.target.value })} />
      </Field>
      <Field label="Work e-mail" error={err('email')}>
        <Input required type="email" autoComplete="email" value={form.email} onChange={(e) => setForm({ ...form, email: e.target.value })} />
      </Field>
      <Field label="Password" hint="At least 10 characters." error={err('password')}>
        <Input required type="password" autoComplete="new-password" minLength={10} value={form.password} onChange={(e) => setForm({ ...form, password: e.target.value })} />
      </Field>
      <Button type="submit" className="w-full" disabled={busy}>{busy ? 'Sending…' : 'Create my workspace'}</Button>
      <p className="text-center text-sm text-slate-600">Already have an account? <Link to="/login" className="font-medium text-brand-700 hover:underline">Sign in</Link></p>
    </AuthCard>
  )
}

export function VerifySignupPage() {
  const [params] = useSearchParams()
  const token = params.get('token') ?? ''
  const [done, setDone] = useState<Completed | null>(null)
  const [error, setError] = useState<string | null>(token ? null : 'This link is incomplete. Open it from the e-mail again.')
  const started = useRef(false)

  useEffect(() => {
    if (!token || started.current) return
    started.current = true
    anonymous<Completed>('/auth/signup/verify', { token })
      .then(setDone)
      .catch((ex) => setError(ex instanceof ApiError ? ex.problem.title ?? 'Could not confirm.' : 'Could not confirm. Try again.'))
  }, [token])

  return (
    <AuthCard title={done ? 'Your workspace is ready' : error ? 'Could not confirm' : 'Setting up your workspace…'} onSubmit={(e) => e.preventDefault()}>
      {error && <><Alert>{error}</Alert><Link to="/signup" className="block text-center text-sm text-brand-700 hover:underline">Sign up again</Link></>}
      {!done && !error && <p className="text-sm text-slate-600">Creating roles, numbering rules and starter masters. This takes a few seconds.</p>}
      {done && (
        <>
          <dl className="space-y-2 rounded-md bg-slate-50 p-4 text-sm">
            <div className="flex justify-between gap-3"><dt className="text-slate-500">Organization code</dt><dd className="font-semibold text-slate-900">{done.tenantCode}</dd></div>
            <div className="flex justify-between gap-3"><dt className="text-slate-500">Company</dt><dd className="text-slate-900">{done.tenantName}</dd></div>
            <div className="flex justify-between gap-3"><dt className="text-slate-500">Plan</dt><dd className="text-slate-900">{done.planName}{done.trialEndsOn && `, until ${date(done.trialEndsOn)}`}</dd></div>
          </dl>
          <p className="text-sm text-slate-600">Sign in with your e-mail and password, then add your company, branches and team.</p>
          <Link to="/login" state={{ tenantCode: done.tenantCode, email: done.email }}
            className="block rounded-md bg-brand-700 px-4 py-2 text-center text-sm font-medium text-white hover:bg-brand-800">Sign in to {done.tenantCode}</Link>
        </>
      )}
    </AuthCard>
  )
}
