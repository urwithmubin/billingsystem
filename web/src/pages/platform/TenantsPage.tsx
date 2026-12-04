import { useQuery } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { api, json } from '../../lib/api'
import { date } from '../../lib/format'
import { useSave } from '../../lib/useSave'
import { DataTable } from '../../components/DataTable'
import { DocumentStatus } from '../../components/DocumentStatus'
import { Alert, Button, Card, Field, Input, Modal, Select, fieldErrors } from '../../components/ui'
import { subscriptionStates, type UpgradeRequest } from '../../lib/subscription'
import type { Plan } from './PlansPage'

type Tenant = {
  id: string; code: string; name: string; status: number; createdAt: string; users: number; adminEmail: string | null
  planId: string | null; planName: string | null; subscription: number; subscriptionEndsOn: string | null; graceDays: number
}
type PlanForm = { planId: string; endsOn: string; graceDays: string }

const addDays = (days: number) => {
  const d = new Date()
  d.setDate(d.getDate() + days)
  return d.toLocaleDateString('en-CA')
}

const tenantStatuses: Record<number, { label: string; tone: string }> = {
  1: { label: 'Active', tone: 'bg-green-50 text-green-700 ring-green-200' },
  2: { label: 'Suspended', tone: 'bg-amber-50 text-amber-800 ring-amber-200' },
  3: { label: 'Closed', tone: 'bg-slate-100 text-slate-500 ring-slate-200' },
}

const blank = { code: '', name: '', adminEmail: '', adminName: '', adminPassword: '' }

/** Super-admin onboarding: create tenants with their first admin, suspend and re-activate them. */
export function TenantsPage() {
  const tenants = useQuery({ queryKey: ['/platform/tenants'], queryFn: () => api<Tenant[]>('/platform/tenants') })
  const [creating, setCreating] = useState(false)
  const [form, setForm] = useState(blank)
  const [suspending, setSuspending] = useState<Tenant | null>(null)
  const [reason, setReason] = useState('')
  const [created, setCreated] = useState<Tenant | null>(null)
  const plans = useQuery({ queryKey: ['/platform/plans'], queryFn: () => api<Plan[]>('/platform/plans') })
  const [planning, setPlanning] = useState<Tenant | null>(null)
  const [planForm, setPlanForm] = useState<PlanForm>({ planId: '', endsOn: '', graceDays: '15' })
  const changePlan = useSave(() => api<Tenant>(`/platform/tenants/${planning!.id}/subscription`, json({
    planId: planForm.planId || null, endsOn: planForm.planId && planForm.endsOn ? planForm.endsOn : null, graceDays: Number(planForm.graceDays || 0),
  }, 'PUT')), [['/platform/tenants'], ['/platform/plans']], () => setPlanning(null))

  function openPlan(t: Tenant) {
    changePlan.setProblem(null)
    setPlanForm({ planId: t.planId ?? '', endsOn: t.subscriptionEndsOn ?? '', graceDays: String(t.graceDays) })
    setPlanning(t)
  }

  function pickPlan(planId: string) {
    const plan = plans.data?.find((p) => p.id === planId)
    setPlanForm({ ...planForm, planId, endsOn: plan?.defaultDays ? addDays(plan.defaultDays) : planForm.endsOn })
  }

  const create = useSave(() => api<Tenant>('/platform/tenants', json(form)), [['/platform/tenants']], (t) => { setCreating(false); setCreated(t); setForm(blank) })
  const change = useSave(({ tenant, action }: { tenant: Tenant; action: 'suspend' | 'activate' }) =>
    api<Tenant>(`/platform/tenants/${tenant.id}/${action}`, json({ reason: reason || null })), [['/platform/tenants']], () => setSuspending(null))
  const err = (f: string) => fieldErrors(create.problem?.errors, f)

  function submit(e: FormEvent) {
    e.preventDefault()
    create.mutate(undefined)
  }

  return (
    <div className="space-y-6">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div>
          <h1 className="text-2xl font-semibold text-slate-900">Tenants</h1>
          <p className="mt-1 text-sm text-slate-500">Each tenant is a separate customer workspace with its own users, companies and data.</p>
        </div>
        <Button onClick={() => { create.setProblem(null); setCreating(true) }}>New tenant</Button>
      </div>

      {created && (
        <p className="rounded-md bg-green-50 px-4 py-2 text-sm text-green-800">
          {created.name} is ready. Its admin signs in with organization code <strong>{created.code}</strong> and {created.adminEmail}.
        </p>
      )}
      {change.problem && <Alert>{change.problem.title}</Alert>}
      <PlanRequests />

      <Card title={tenants.data ? `${tenants.data.length} tenants` : ''}>
        <DataTable
          rows={tenants.data}
          loading={tenants.isLoading}
          empty="No tenants yet."
          columns={[
            { header: 'Code', cell: (t) => <span className="font-medium text-slate-900">{t.code}</span> },
            { header: 'Name', cell: (t) => t.name },
            { header: 'Admin', cell: (t) => t.adminEmail ?? '–', className: 'hidden md:table-cell' },
            { header: 'Users', cell: (t) => t.users, className: 'text-right' },
            {
              header: 'Plan',
              cell: (t) => (
                <button type="button" className="text-left hover:underline" onClick={() => openPlan(t)} title="Change plan">
                  <span className="text-slate-900">{t.planName ?? 'Unlimited'}</span>
                  {t.subscription > 0 && <span className="block text-xs text-slate-500">
                    {subscriptionStates[t.subscription]?.label}{t.subscriptionEndsOn ? ` · ends ${date(t.subscriptionEndsOn)}` : ''}
                  </span>}
                </button>
              ),
            },
            { header: 'Since', cell: (t) => date(t.createdAt.slice(0, 10)), className: 'whitespace-nowrap hidden md:table-cell' },
            { header: 'Status', cell: (t) => <DocumentStatus status={t.status} labels={tenantStatuses} /> },
            {
              header: '', className: 'text-right',
              cell: (t) => t.status === 1
                ? <Button variant="ghost" onClick={() => { setReason(''); change.setProblem(null); setSuspending(t) }}>Suspend…</Button>
                : t.status === 2 ? <Button variant="secondary" disabled={change.isPending} onClick={() => change.mutate({ tenant: t, action: 'activate' })}>Activate</Button> : null,
            },
          ]}
        />
      </Card>

      <Modal title="New tenant" open={creating} onClose={() => setCreating(false)}>
        <form onSubmit={submit} className="grid gap-4 sm:grid-cols-2">
          <Field label="Organization code" hint="Users type this to sign in." error={err('code')}>
            <Input required autoFocus maxLength={20} value={form.code} onChange={(e) => setForm({ ...form, code: e.target.value.toUpperCase() })} />
          </Field>
          <Field label="Name" error={err('name')}><Input required maxLength={200} value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} /></Field>
          <Field label="Admin name" error={err('adminName')}><Input required value={form.adminName} onChange={(e) => setForm({ ...form, adminName: e.target.value })} /></Field>
          <Field label="Admin e-mail" error={err('adminEmail')}><Input required type="email" value={form.adminEmail} onChange={(e) => setForm({ ...form, adminEmail: e.target.value })} /></Field>
          <Field label="Temporary password" hint="At least 10 characters. Share it securely." className="sm:col-span-2" error={err('adminPassword')}>
            <Input required type="password" autoComplete="new-password" minLength={10} value={form.adminPassword} onChange={(e) => setForm({ ...form, adminPassword: e.target.value })} />
          </Field>
          {create.problem && !create.problem.errors && <div className="sm:col-span-2"><Alert>{create.problem.title}</Alert></div>}
          <p className="text-xs text-slate-500 sm:col-span-2">Creates the standard roles, numbering rules and expense categories. The admin then adds companies, branches and users.</p>
          <div className="flex justify-end sm:col-span-2"><Button type="submit" disabled={create.isPending}>Create tenant</Button></div>
        </form>
      </Modal>

      <Modal title={`Plan for ${planning?.code ?? ''}`} open={planning !== null} onClose={() => setPlanning(null)}>
        <div className="grid gap-4 sm:grid-cols-3">
          <Field label="Plan" className="sm:col-span-3" error={fieldErrors(changePlan.problem?.errors, 'planId')}>
            <Select value={planForm.planId} onChange={(e) => pickPlan(e.target.value)}>
              <option value="">Unlimited (no plan)</option>
              {plans.data?.filter((p) => p.isActive || p.id === planForm.planId).map((p) => <option key={p.id} value={p.id}>{p.name}</option>)}
            </Select>
          </Field>
          {planForm.planId && <>
            <Field label="Ends on" hint="Blank: no end date." className="sm:col-span-2">
              <Input type="date" value={planForm.endsOn} onChange={(e) => setPlanForm({ ...planForm, endsOn: e.target.value })} />
            </Field>
            <Field label="Grace days" hint="Then read-only." error={fieldErrors(changePlan.problem?.errors, 'graceDays')}>
              <Input type="number" min={0} max={90} value={planForm.graceDays} onChange={(e) => setPlanForm({ ...planForm, graceDays: e.target.value })} />
            </Field>
          </>}
          {changePlan.problem && !changePlan.problem.errors && <div className="sm:col-span-3"><Alert>{changePlan.problem.title}</Alert></div>}
          <p className="text-xs text-slate-500 sm:col-span-3">Takes effect for the tenant's users within a minute. Existing data above a lower limit is kept; only new records are blocked.</p>
          <div className="flex justify-end sm:col-span-3">
            <Button disabled={changePlan.isPending} onClick={() => changePlan.mutate(undefined)}>Save plan</Button>
          </div>
        </div>
      </Modal>

      <Modal title={`Suspend ${suspending?.code ?? ''}`} open={suspending !== null} onClose={() => setSuspending(null)}>
        <div className="space-y-4">
          <p className="text-sm text-slate-600">Its users are signed out and cannot sign in until you activate it again. No data is deleted.</p>
          <Field label="Reason"><Input autoFocus value={reason} onChange={(e) => setReason(e.target.value)} /></Field>
          {change.problem && <Alert>{change.problem.title}</Alert>}
          <div className="flex justify-end">
            <Button disabled={!reason.trim() || change.isPending} onClick={() => change.mutate({ tenant: suspending!, action: 'suspend' })}>Suspend tenant</Button>
          </div>
        </div>
      </Modal>
    </div>
  )
}

/** Plan requests from tenant admins, newest first, approved or declined here. */
function PlanRequests() {
  const requests = useQuery({ queryKey: ['/platform/upgrade-requests'], queryFn: () => api<UpgradeRequest[]>('/platform/upgrade-requests') })
  const [deciding, setDeciding] = useState<{ request: UpgradeRequest; approve: boolean } | null>(null)
  const [endsOn, setEndsOn] = useState('')
  const [note, setNote] = useState('')
  const decide = useSave(() => api<UpgradeRequest>(`/platform/upgrade-requests/${deciding!.request.id}/${deciding!.approve ? 'approve' : 'decline'}`,
    json({ endsOn: endsOn || null, note: note || null })), [['/platform/upgrade-requests'], ['/platform/tenants'], ['/platform/plans']], () => setDeciding(null))

  if (!requests.data?.length) return null
  return (
    <Card title={`${requests.data.length} plan request${requests.data.length === 1 ? '' : 's'} waiting`}>
      <ul className="-my-2 divide-y divide-slate-100">
        {requests.data.map((r) => (
          <li key={r.id} className="flex flex-wrap items-center justify-between gap-3 py-3 text-sm">
            <div>
              <p className="text-slate-900"><strong>{r.tenantName}</strong> ({r.tenantCode}): {r.fromPlanName ?? 'Unlimited'} → <strong>{r.planName}</strong></p>
              <p className="text-xs text-slate-500">{r.requestedByName} · {r.requestedByEmail} · {date(r.createdAt.slice(0, 10))}{r.note && <> · “{r.note}”</>}</p>
            </div>
            <div className="flex gap-2">
              <Button variant="secondary" onClick={() => { decide.setProblem(null); setNote(''); setEndsOn(''); setDeciding({ request: r, approve: false }) }}>Decline…</Button>
              <Button onClick={() => { decide.setProblem(null); setNote(''); setEndsOn(''); setDeciding({ request: r, approve: true }) }}>Approve…</Button>
            </div>
          </li>
        ))}
      </ul>
      <Modal title={deciding ? `${deciding.approve ? 'Approve' : 'Decline'} ${deciding.request.planName} for ${deciding.request.tenantCode}` : ''} open={deciding !== null} onClose={() => setDeciding(null)}>
        {deciding && (
          <div className="space-y-4">
            {deciding.approve && (
              <Field label="Ends on" hint="Blank: the plan's default length from today." error={fieldErrors(decide.problem?.errors, 'endsOn')}>
                <Input type="date" value={endsOn} onChange={(e) => setEndsOn(e.target.value)} />
              </Field>
            )}
            <Field label={deciding.approve ? 'Message to the customer (optional)' : 'Reason'} error={fieldErrors(decide.problem?.errors, 'note')}>
              <Input autoFocus maxLength={1000} value={note} onChange={(e) => setNote(e.target.value)} />
            </Field>
            {decide.problem && !decide.problem.errors && <Alert>{decide.problem.title}</Alert>}
            <p className="text-xs text-slate-500">{deciding.request.requestedByEmail} gets an e-mail with the decision.</p>
            <div className="flex justify-end">
              <Button disabled={decide.isPending || (!deciding.approve && !note.trim())} onClick={() => decide.mutate(undefined)}>
                {deciding.approve ? 'Approve and switch plan' : 'Decline request'}
              </Button>
            </div>
          </div>
        )}
      </Modal>
    </Card>
  )
}
