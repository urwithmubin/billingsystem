import { useQuery } from '@tanstack/react-query'
import { api } from '../../lib/api'
import { useList } from '../../lib/options'
import { money } from '../../lib/format'
import { useUrlFilters } from '../../components/ListFilters'
import { Card, Field, Input, Select } from '../../components/ui'

type Row = { projectId: string; projectCode: string; employeeId: string; employeeCode: string; employeeName: string; method: number; hours: number; allocatedDays: number; cost: number }

const monthStart = () => { const d = new Date(); return new Date(d.getFullYear(), d.getMonth(), 1).toLocaleDateString('en-CA') }

/** Employee cost charged to projects for a period: timesheet hours × hourly rate, or allocation share × monthly rate. */
export function EmployeeCostPage() {
  const filters = useUrlFilters()
  const projects = useList('/projects')
  const from = filters.get('from') || monthStart()
  const to = filters.get('to') || new Date().toLocaleDateString('en-CA')
  const query = new URLSearchParams({ from, to })
  if (filters.get('projectId')) query.set('projectId', filters.get('projectId'))
  const rows = useQuery({ queryKey: ['employee-cost', query.toString()], queryFn: () => api<Row[]>(`/reports/project-employee-cost?${query}`) })
  const byProject = Object.entries(Object.groupBy(rows.data ?? [], (r) => r.projectCode))
  const total = rows.data?.reduce((s, r) => s + r.cost, 0) ?? 0

  return (
    <div className="space-y-6">
      <h1 className="text-2xl font-semibold text-slate-900">Project employee cost</h1>
      <div className="flex flex-wrap items-end gap-3">
        <Field label="From"><Input type="date" value={from} onChange={(e) => filters.set('from', e.target.value)} /></Field>
        <Field label="To"><Input type="date" value={to} onChange={(e) => filters.set('to', e.target.value)} /></Field>
        <Field label="Project">
          <Select className="w-56" value={filters.get('projectId')} onChange={(e) => filters.set('projectId', e.target.value)}>
            <option value="">All projects</option>
            {projects.map((p) => <option key={p.id} value={p.id}>{p.code} · {p.name}</option>)}
          </Select>
        </Field>
      </div>
      <Card title={rows.data ? `₹${money(total)} across ${byProject.length} projects` : 'Loading…'}>
        {byProject.length === 0 && rows.data && <p className="text-sm text-slate-500">No hours or allocations in this period.</p>}
        <div className="space-y-6">
          {byProject.map(([code, list]) => (
            <div key={code} className="-mx-5 overflow-x-auto">
              <table className="w-full min-w-[640px] text-left text-sm">
                <thead className="bg-slate-50 text-xs tracking-wide text-slate-500 uppercase">
                  <tr>
                    <th className="px-3 py-2 pl-5 font-medium">{code}</th>
                    <th className="px-3 py-2 font-medium">Costed by</th>
                    <th className="px-3 py-2 text-right font-medium">Hours</th>
                    <th className="px-3 py-2 text-right font-medium">Allocated days</th>
                    <th className="px-3 py-2 pr-5 text-right font-medium">Cost</th>
                  </tr>
                </thead>
                <tbody className="divide-y divide-slate-100">
                  {list!.map((r) => (
                    <tr key={r.employeeId}>
                      <td className="px-3 py-2 pl-5">{r.employeeCode} · {r.employeeName}</td>
                      <td className="px-3 py-2 text-slate-600">{r.method === 1 ? 'Timesheet' : 'Allocation'}</td>
                      <td className="px-3 py-2 text-right tabular-nums">{r.hours || '–'}</td>
                      <td className="px-3 py-2 text-right tabular-nums">{r.allocatedDays || '–'}</td>
                      <td className="px-3 py-2 pr-5 text-right tabular-nums">{money(r.cost)}</td>
                    </tr>
                  ))}
                  <tr className="font-semibold">
                    <td className="px-3 py-2 pl-5" colSpan={4}>Total</td>
                    <td className="px-3 py-2 pr-5 text-right tabular-nums">{money(list!.reduce((s, r) => s + r.cost, 0))}</td>
                  </tr>
                </tbody>
              </table>
            </div>
          ))}
        </div>
      </Card>
    </div>
  )
}
