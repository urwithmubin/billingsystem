import { useQuery } from '@tanstack/react-query'
import QRCode from 'qrcode'
import { useEffect, useState } from 'react'
import { useLocation } from 'react-router-dom'
import { api, json } from '../lib/api'
import { useAccess } from '../lib/access'
import { useAuth } from '../lib/auth'
import { date, today } from '../lib/format'
import { useSave } from '../lib/useSave'
import { DataTable } from '../components/DataTable'
import { Alert, Button, Card, Field, Input, Select, fieldErrors } from '../components/ui'

type MfaStatus = { enabled: boolean; recoveryCodesLeft: number }
type MfaSetup = { secret: string; otpAuthUri: string }
type Delegation = {
  id: string; fromUserId: string; fromUserName: string; toUserId: string; toUserName: string
  startsOn: string; endsOn: string; reason: string | null; cancelled: boolean; state: string
}
type Person = { id: string; name: string }

/** The signed-in user's own security settings and out-of-office cover. */
export function AccountPage() {
  const { user } = useAuth()
  const { hash } = useLocation()
  useEffect(() => {
    if (hash) document.getElementById(hash.slice(1))?.scrollIntoView()
  }, [hash])

  return (
    <div className="max-w-4xl space-y-6">
      <div>
        <h1 className="text-2xl font-semibold text-slate-900">My account</h1>
        <p className="mt-1 text-sm text-slate-600">{user?.displayName} · {user?.email} · {user?.tenantName}</p>
      </div>
      <TwoStepCard />
      <PasswordCard />
      <DelegationCard />
    </div>
  )
}

function PasswordCard() {
  const [form, setForm] = useState({ currentPassword: '', newPassword: '' })
  const save = useSave(() => api('/auth/change-password', json(form)), [], () => setForm({ currentPassword: '', newPassword: '' }))
  const errors = save.problem?.errors
  return (
    <Card title="Password">
      <form className="grid gap-3 sm:grid-cols-[1fr_1fr_auto] sm:items-end" onSubmit={(e) => { e.preventDefault(); save.mutate(undefined) }}>
        <Field label="Current password" error={fieldErrors(errors, 'currentPassword')}>
          <Input type="password" autoComplete="current-password" value={form.currentPassword} onChange={(e) => setForm({ ...form, currentPassword: e.target.value })} required />
        </Field>
        <Field label="New password" error={fieldErrors(errors, 'newPassword')}>
          <Input type="password" autoComplete="new-password" value={form.newPassword} onChange={(e) => setForm({ ...form, newPassword: e.target.value })} required />
        </Field>
        <Button type="submit" disabled={save.isPending}>Change password</Button>
      </form>
      <p className="mt-2 text-xs text-slate-500">At least 10 characters, with letters and digits. Changing it signs you out on other devices.</p>
      {save.isSuccess && <p className="mt-3 text-sm text-green-700">Password changed.</p>}
    </Card>
  )
}

function TwoStepCard() {
  const status = useQuery({ queryKey: ['mfa'], queryFn: () => api<MfaStatus>('/auth/mfa') })
  const [setup, setSetup] = useState<MfaSetup | null>(null)
  const [qr, setQr] = useState<string | null>(null)
  const [code, setCode] = useState('')
  const [password, setPassword] = useState('')
  const [codes, setCodes] = useState<string[] | null>(null)

  const start = useSave(() => api<MfaSetup>('/auth/mfa/setup', { method: 'POST' }), [], async (s) => {
    setSetup(s)
    setCodes(null)
    setQr(await QRCode.toDataURL(s.otpAuthUri, { margin: 1, width: 200 }))
  })
  const enable = useSave(() => api<{ recoveryCodes: string[] }>('/auth/mfa/enable', json({ code })), [['mfa']], (r) => {
    setCodes(r.recoveryCodes)
    setSetup(null)
    setCode('')
  })
  const regenerate = useSave(() => api<{ recoveryCodes: string[] }>('/auth/mfa/recovery-codes', json({ code })), [['mfa']], (r) => {
    setCodes(r.recoveryCodes)
    setCode('')
  })
  const disable = useSave(() => api('/auth/mfa/disable', json({ password })), [['mfa']], () => {
    setPassword('')
    setCodes(null)
  })

  const on = status.data?.enabled
  return (
    <Card title="Two-step sign-in" actions={status.data && (
      <span className={`rounded-full px-2.5 py-0.5 text-xs font-medium ${on ? 'bg-green-100 text-green-800' : 'bg-slate-100 text-slate-600'}`}>{on ? 'On' : 'Off'}</span>
    )}>
      <div className="space-y-4 text-sm">
        <p className="text-slate-600">
          With two-step sign-in, signing in also needs a 6-digit code from an authenticator app on your phone
          (Google Authenticator, Microsoft Authenticator, 1Password and others).
        </p>

        {codes && (
          <div className="rounded-lg border border-amber-300 bg-amber-50 p-4">
            <p className="font-medium text-amber-900">Save these recovery codes now</p>
            <p className="mt-1 text-amber-900">Each one signs you in once if you lose your phone. They will not be shown again.</p>
            <ul className="mt-3 grid grid-cols-2 gap-x-6 gap-y-1 font-mono text-slate-900 sm:grid-cols-5">{codes.map((c) => <li key={c}>{c}</li>)}</ul>
            <div className="mt-3 flex gap-2">
              <Button variant="secondary" onClick={() => navigator.clipboard?.writeText(codes.join('\n'))}>Copy</Button>
              <Button variant="secondary" onClick={() => {
                const url = URL.createObjectURL(new Blob([`${codes.join('\n')}\n`], { type: 'text/plain' }))
                Object.assign(document.createElement('a'), { href: url, download: 'recovery-codes.txt' }).click()
                URL.revokeObjectURL(url)
              }}>Download</Button>
            </div>
          </div>
        )}

        {!on && !setup && <Button onClick={() => start.mutate(undefined)} disabled={start.isPending}>Set up two-step sign-in</Button>}
        {start.problem && <Alert>{start.problem.title}</Alert>}

        {!on && setup && (
          <div className="grid gap-4 sm:grid-cols-[200px_1fr]">
            {qr && <img src={qr} alt="QR code to scan with your authenticator app" className="h-[200px] w-[200px] rounded border border-slate-200" />}
            <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); enable.mutate(undefined) }}>
              <ol className="list-decimal space-y-1 pl-5 text-slate-700">
                <li>Scan the QR code with your authenticator app.</li>
                <li>Can't scan? Enter this key instead: <code className="break-all rounded bg-slate-100 px-1.5 py-0.5 font-mono">{setup.secret.match(/.{1,4}/g)?.join(' ')}</code></li>
                <li>Type the 6-digit code the app shows.</li>
              </ol>
              <Field label="Code from the app" error={fieldErrors(enable.problem?.errors, 'code')}>
                <Input value={code} onChange={(e) => setCode(e.target.value)} inputMode="numeric" autoComplete="one-time-code" maxLength={7} required autoFocus className="w-40" />
              </Field>
              {enable.problem && !enable.problem.errors && <Alert>{enable.problem.title}</Alert>}
              <div className="flex gap-2">
                <Button type="submit" disabled={enable.isPending}>Turn on</Button>
                <Button variant="ghost" onClick={() => setSetup(null)}>Cancel</Button>
              </div>
            </form>
          </div>
        )}

        {on && (
          <div className="grid gap-6 sm:grid-cols-2">
            <form className="space-y-2" onSubmit={(e) => { e.preventDefault(); regenerate.mutate(undefined) }}>
              <p className="font-medium text-slate-800">Recovery codes</p>
              <p className="text-slate-600">{status.data?.recoveryCodesLeft} unused. Running low? Make a new set; the old ones stop working.</p>
              <div className="flex items-end gap-2">
                <Field label="Code from the app" error={fieldErrors(regenerate.problem?.errors, 'code')}>
                  <Input value={code} onChange={(e) => setCode(e.target.value)} inputMode="numeric" maxLength={7} required className="w-32" />
                </Field>
                <Button type="submit" variant="secondary" disabled={regenerate.isPending}>New codes</Button>
              </div>
            </form>
            <form className="space-y-2" onSubmit={(e) => { e.preventDefault(); disable.mutate(undefined) }}>
              <p className="font-medium text-slate-800">Turn off</p>
              <p className="text-slate-600">Signing in will need only your password again.</p>
              <div className="flex items-end gap-2">
                <Field label="Password" error={fieldErrors(disable.problem?.errors, 'password')}>
                  <Input type="password" value={password} onChange={(e) => setPassword(e.target.value)} autoComplete="current-password" required />
                </Field>
                <Button type="submit" variant="secondary" disabled={disable.isPending}>Turn off</Button>
              </div>
            </form>
          </div>
        )}
      </div>
    </Card>
  )
}

function DelegationCard() {
  const { user } = useAuth()
  const { can } = useAccess()
  const manager = can('setup.workflow.manage')
  const [all, setAll] = useState(false)
  const list = useQuery({ queryKey: ['delegations', all], queryFn: () => api<Delegation[]>(`/approval-delegations${all ? '?all=true' : ''}`) })
  const people = useQuery({ queryKey: ['delegation-people'], queryFn: () => api<Person[]>('/approval-delegations/people') }).data ?? []
  const blank = { fromUserId: '', toUserId: '', startsOn: today(), endsOn: today(), reason: '' }
  const [form, setForm] = useState(blank)
  const create = useSave(() => api('/approval-delegations', json({ ...form, fromUserId: form.fromUserId || null, reason: form.reason || null })), [['delegations']], () => setForm(blank))
  const cancel = useSave((id: string) => api(`/approval-delegations/${id}/cancel`, { method: 'POST' }), [['delegations']])
  const errors = create.problem?.errors
  const from = form.fromUserId || user?.id

  return (
    <section id="delegation" className="scroll-mt-6">
      <Card title="Hand over my approvals" actions={manager && (
        <label className="flex items-center gap-2 text-sm text-slate-600"><input type="checkbox" checked={all} onChange={(e) => setAll(e.target.checked)} /> Show everyone's</label>
      )}>
        <p className="mb-4 text-sm text-slate-600">
          Going on leave? Pick a colleague to approve in your place for those dates. They see your approvals in their inbox,
          the history shows they acted for you, and you can cancel it at any time. They still need access to the module (for example invoices) to open the document.
        </p>
        <form className="grid gap-3 sm:grid-cols-2 lg:grid-cols-[1fr_1fr_150px_150px]" onSubmit={(e) => { e.preventDefault(); create.mutate(undefined) }}>
          {manager && (
            <Field label="Approvals of" error={fieldErrors(errors, 'fromUserId')}>
              <Select value={form.fromUserId} onChange={(e) => setForm({ ...form, fromUserId: e.target.value })}>
                <option value="">Me</option>
                {people.filter((p) => p.id !== user?.id).map((p) => <option key={p.id} value={p.id}>{p.name}</option>)}
              </Select>
            </Field>
          )}
          <Field label="Hand over to" error={fieldErrors(errors, 'toUserId')}>
            <Select value={form.toUserId} onChange={(e) => setForm({ ...form, toUserId: e.target.value })} required>
              <option value="">Pick a colleague…</option>
              {people.filter((p) => p.id !== from).map((p) => <option key={p.id} value={p.id}>{p.name}</option>)}
            </Select>
          </Field>
          <Field label="From" error={fieldErrors(errors, 'startsOn')}>
            <Input type="date" value={form.startsOn} onChange={(e) => setForm({ ...form, startsOn: e.target.value })} required />
          </Field>
          <Field label="To" error={fieldErrors(errors, 'endsOn')}>
            <Input type="date" value={form.endsOn} onChange={(e) => setForm({ ...form, endsOn: e.target.value })} required />
          </Field>
          <Field label="Reason (optional)" error={fieldErrors(errors, 'reason')} className={manager ? 'lg:col-span-3' : 'sm:col-span-2 lg:col-span-3'}>
            <Input value={form.reason} onChange={(e) => setForm({ ...form, reason: e.target.value })} placeholder="e.g. Annual leave" maxLength={300} />
          </Field>
          <div className="flex items-end"><Button type="submit" disabled={create.isPending}>Hand over</Button></div>
        </form>
        {create.problem && !errors && <div className="mt-3"><Alert>{create.problem.title}</Alert></div>}
        <div className="mt-5">
          <DataTable
            rows={list.data}
            loading={list.isLoading}
            empty="No hand-overs yet."
            columns={[
              { header: 'Approvals of', cell: (d) => d.fromUserName },
              { header: 'Covered by', cell: (d) => d.toUserName },
              { header: 'Dates', cell: (d) => `${date(d.startsOn)} – ${date(d.endsOn)}`, className: 'whitespace-nowrap' },
              { header: 'Reason', cell: (d) => d.reason ?? '–', className: 'hidden md:table-cell' },
              { header: 'State', cell: (d) => <span className={d.state === 'Active' ? 'font-medium text-green-700' : 'text-slate-500'}>{d.state}</span> },
              {
                header: '', cell: (d) => (d.state === 'Active' || d.state === 'Scheduled') && (d.fromUserId === user?.id || manager)
                  ? <Button variant="ghost" onClick={() => cancel.mutate(d.id)}>Cancel</Button> : null,
              },
            ]}
          />
        </div>
      </Card>
    </section>
  )
}
