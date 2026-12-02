import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { api, json } from '../../lib/api'
import { useAccess } from '../../lib/access'
import { useList } from '../../lib/options'
import { useSave } from '../../lib/useSave'
import { date, today } from '../../lib/format'
import { DataTable } from '../../components/DataTable'
import { useUrlFilters } from '../../components/ListFilters'
import { Alert, Button, Card, Field, Input, Modal, Select, fieldErrors } from '../../components/ui'

type Allocation = {
  id: string; employeeId: string; employeeCode: string; employeeName: string; projectId: string; projectCode: string; projectName: string
  role: string | null; allocationPercent: number; fromDate: string; toDate: string | null
}
type Form = { id?: string; employeeId: string; projectId: string; role: string | null; allocationPercent: number | null; fromDate: string; toDate: string | null }

/** Who works on which project, at what share of their time (PRD section 21). */
export function AllocationsPage() {
  const { can } = useAccess()
  const filters = useUrlFilters()
  const employees = useList('/employees')
  const projects = useList('/projects')
  const query = new URLSearchParams()
  for (const key of ['projectId', 'employeeId']) if (filters.get(key)) query.set(key, filters.get(key))
  const rows = useQuery({ queryKey: ['/project-allocations', query.toString()], queryFn: () => api<Allocation[]>(`/project-allocations?${query}`) })
  const [form, setForm] = useState<Form | null>(null)
  const save = useSave((f: Form) => api(f.id ? `/project-allocations/${f.id}` : '/project-allocations', json(f, f.id ? 'PUT' : 'POST')), [['/project-allocations']], () => setForm(null))
  const remove = useSave((id: string) => api(`/project-allocations/${id}`, { method: 'DELETE' }), [['/project-allocations']], () => setForm(null))
  const err = (name: string) => fieldErrors(save.problem?.errors, name)
  const manage = can('employees.manage')

  return (
    <div className="space-y-6">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <h1 className="text-2xl font-semibold text-slate-900">Project allocations</h1>
        {manage && <Button onClick={() => { save.setProblem(null); setForm({ employeeId: '', projectId: filters.get('projectId'), role: null, allocationPercent: 100, fromDate: today(), toDate: null }) }}>New allocation</Button>}
      </div>
      <Card
        title={rows.data ? `${rows.data.length} allocations` : ''}
        actions={
          <div className="flex flex-wrap gap-2">
            <Select aria-label="Project" className="w-44" value={filters.get('projectId')} onChange={(e) => filters.set('projectId', e.target.value)}>
              <option value="">All projects</option>
              {projects.map((p) => <option key={p.id} value={p.id}>{p.code} · {p.name}</option>)}
            </Select>
            <Select aria-label="Employee" className="w-44" value={filters.get('employeeId')} onChange={(e) => filters.set('employeeId', e.target.value)}>
              <option value="">All employees</option>
              {employees.map((x) => <option key={x.id} value={x.id}>{x.code} · {x.name}</option>)}
            </Select>
          </div>
        }
      >
        <DataTable
          rows={rows.data}
          loading={rows.isLoading}
          empty="No allocations yet."
          onRowClick={manage ? (r) => { save.setProblem(null); setForm({ ...r }) } : undefined}
          columns={[
            { header: 'Project', cell: (r) => <span><span className="font-medium">{r.projectCode}</span> <span className="text-slate-500">{r.projectName}</span></span> },
            { header: 'Employee', cell: (r) => `${r.employeeCode} · ${r.employeeName}` },
            { header: 'Role', cell: (r) => r.role ?? '–', className: 'hidden md:table-cell' },
            { header: 'Share', cell: (r) => `${r.allocationPercent}%`, className: 'text-right' },
            { header: 'Period', cell: (r) => `${date(r.fromDate)} – ${r.toDate ? date(r.toDate) : 'open'}`, className: 'hidden md:table-cell whitespace-nowrap' },
          ]}
        />
      </Card>

      <Modal title={form?.id ? 'Edit allocation' : 'New allocation'} open={form !== null} onClose={() => setForm(null)}>
        {form && (
          <form className="grid gap-4 sm:grid-cols-2" onSubmit={(e) => { e.preventDefault(); save.mutate(form) }}>
            <Field label="Employee" error={err('employeeId')}>
              <Select required value={form.employeeId} onChange={(e) => setForm({ ...form, employeeId: e.target.value })}>
                <option value="">Select…</option>
                {employees.map((x) => <option key={x.id} value={x.id}>{x.code} · {x.name}</option>)}
              </Select>
            </Field>
            <Field label="Project" error={err('projectId')}>
              <Select required value={form.projectId} onChange={(e) => setForm({ ...form, projectId: e.target.value })}>
                <option value="">Select…</option>
                {projects.map((p) => <option key={p.id} value={p.id}>{p.code} · {p.name}</option>)}
              </Select>
            </Field>
            <Field label="Role" error={err('role')}><Input value={form.role ?? ''} onChange={(e) => setForm({ ...form, role: e.target.value || null })} /></Field>
            <Field label="Share of time (%)" error={err('allocationPercent')}>
              <Input type="number" min="1" max="100" step="any" required value={form.allocationPercent ?? ''} onChange={(e) => setForm({ ...form, allocationPercent: e.target.value === '' ? null : Number(e.target.value) })} />
            </Field>
            <Field label="From" error={err('fromDate')}><Input type="date" required value={form.fromDate} onChange={(e) => setForm({ ...form, fromDate: e.target.value })} /></Field>
            <Field label="To" error={err('toDate')} hint="Blank while ongoing"><Input type="date" value={form.toDate ?? ''} onChange={(e) => setForm({ ...form, toDate: e.target.value || null })} /></Field>
            {save.problem && !save.problem.errors && <div className="sm:col-span-2"><Alert>{save.problem.title}</Alert></div>}
            <div className="flex justify-between sm:col-span-2">
              {form.id ? <Button type="button" variant="ghost" onClick={() => remove.mutate(form.id!)}>Remove</Button> : <span />}
              <Button type="submit" disabled={save.isPending}>Save</Button>
            </div>
          </form>
        )}
      </Modal>
    </div>
  )
}
