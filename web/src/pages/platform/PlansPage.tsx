import { useQuery } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { api, json } from '../../lib/api'
import { useSave } from '../../lib/useSave'
import { planFeatures } from '../../lib/subscription'
import { DataTable } from '../../components/DataTable'
import { Alert, Button, Card, Field, Input, Modal, StatusBadge, fieldErrors } from '../../components/ui'

export type Plan = {
  id: string; code: string; name: string; description: string | null; features: string[]; maxUsers: number | null; maxCompanies: number | null
  maxProjects: number | null; maxStorageMb: number | null; maxInvoicesPerMonth: number | null; defaultDays: number | null; isActive: boolean; tenants: number
}

const limits = [
  ['maxUsers', 'Users'], ['maxCompanies', 'Companies'], ['maxProjects', 'Projects'], ['maxStorageMb', 'Storage (MB)'], ['maxInvoicesPerMonth', 'Invoices a month'],
] as const

const limit = (v: number | null) => (v == null ? '∞' : v.toLocaleString('en-IN'))

/** Platform admin: what each plan includes and allows. Changes apply to every tenant on the plan within a minute. */
export function PlansPage() {
  const plans = useQuery({ queryKey: ['/platform/plans'], queryFn: () => api<Plan[]>('/platform/plans') })
  const [editing, setEditing] = useState<Plan | null>(null)
  const save = useSave((p: Plan) => api<Plan>(`/platform/plans/${p.id}`, json(p, 'PUT')), [['/platform/plans'], ['/platform/tenants']], () => setEditing(null))
  const err = (f: string) => fieldErrors(save.problem?.errors, f)
  const num = (v: string) => (v.trim() === '' ? null : Number(v))

  function submit(e: FormEvent) {
    e.preventDefault()
    save.mutate(editing!)
  }

  return (
    <div className="space-y-6">
      <div>
        <h1 className="text-2xl font-semibold text-slate-900">Plans</h1>
        <p className="mt-1 text-sm text-slate-500">Modules and limits per subscription plan. Blank limits mean unlimited. Assign plans to tenants on the Tenants page.</p>
      </div>
      <Card>
        <DataTable
          rows={plans.data}
          loading={plans.isLoading}
          onRowClick={(p) => { save.setProblem(null); setEditing(p) }}
          columns={[
            { header: 'Plan', cell: (p) => <><span className="font-medium text-slate-900">{p.name}</span><span className="block text-xs text-slate-500">{p.code}</span></> },
            { header: 'Modules', cell: (p) => planFeatures.filter((f) => p.features.includes(f.code)).map((f) => f.name).join(', '), className: 'hidden md:table-cell' },
            { header: 'Users', cell: (p) => limit(p.maxUsers), className: 'text-right' },
            { header: 'Companies', cell: (p) => limit(p.maxCompanies), className: 'text-right hidden sm:table-cell' },
            { header: 'Invoices / month', cell: (p) => limit(p.maxInvoicesPerMonth), className: 'text-right hidden lg:table-cell' },
            { header: 'Tenants', cell: (p) => p.tenants, className: 'text-right' },
            { header: 'Status', cell: (p) => <StatusBadge active={p.isActive} /> },
          ]}
        />
      </Card>

      <Modal title={`Edit ${editing?.code ?? ''}`} open={editing !== null} onClose={() => setEditing(null)}>
        {editing && (
          <form onSubmit={submit} className="grid gap-4 sm:grid-cols-2">
            <Field label="Name" error={err('name')}><Input required value={editing.name} onChange={(e) => setEditing({ ...editing, name: e.target.value })} /></Field>
            <Field label="Default length (days)" hint="Used when a tenant moves to this plan." error={err('defaultDays')}>
              <Input type="number" min={1} value={editing.defaultDays ?? ''} onChange={(e) => setEditing({ ...editing, defaultDays: num(e.target.value) })} />
            </Field>
            <Field label="Description" className="sm:col-span-2" error={err('description')}>
              <Input value={editing.description ?? ''} onChange={(e) => setEditing({ ...editing, description: e.target.value })} />
            </Field>
            <fieldset className="sm:col-span-2">
              <legend className="mb-1.5 text-sm font-medium text-slate-700">Modules</legend>
              <div className="flex flex-wrap gap-x-5 gap-y-2">
                {planFeatures.map((f) => (
                  <label key={f.code} className="flex items-center gap-2 text-sm">
                    <input type="checkbox" checked={editing.features.includes(f.code)}
                      onChange={(e) => setEditing({ ...editing, features: e.target.checked ? [...editing.features, f.code] : editing.features.filter((x) => x !== f.code) })} />
                    {f.name}
                  </label>
                ))}
              </div>
              {err('features') && <p className="mt-1 text-sm text-red-700">{err('features')}</p>}
            </fieldset>
            {limits.map(([key, label]) => (
              <Field key={key} label={label} error={err(key)}>
                <Input type="number" min={0} placeholder="Unlimited" value={editing[key] ?? ''} onChange={(e) => setEditing({ ...editing, [key]: num(e.target.value) })} />
              </Field>
            ))}
            <label className="flex items-center gap-2 text-sm sm:col-span-2">
              <input type="checkbox" checked={editing.isActive} onChange={(e) => setEditing({ ...editing, isActive: e.target.checked })} />
              Offered to new tenants
            </label>
            {save.problem && !save.problem.errors && <div className="sm:col-span-2"><Alert>{save.problem.title}</Alert></div>}
            <div className="flex justify-end sm:col-span-2"><Button type="submit" disabled={save.isPending}>Save plan</Button></div>
          </form>
        )}
      </Modal>
    </div>
  )
}
