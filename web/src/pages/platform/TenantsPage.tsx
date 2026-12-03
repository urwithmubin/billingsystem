import { useQuery } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { api, json } from '../../lib/api'
import { date } from '../../lib/format'
import { useSave } from '../../lib/useSave'
import { DataTable } from '../../components/DataTable'
import { DocumentStatus } from '../../components/DocumentStatus'
import { Alert, Button, Card, Field, Input, Modal, fieldErrors } from '../../components/ui'

type Tenant = { id: string; code: string; name: string; status: number; createdAt: string; users: number; adminEmail: string | null }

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
