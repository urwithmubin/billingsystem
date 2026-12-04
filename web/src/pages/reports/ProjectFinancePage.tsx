import { useQuery } from '@tanstack/react-query'
import { api } from '../../lib/api'
import { useList } from '../../lib/options'
import { money } from '../../lib/format'
import { useUrlFilters } from '../../components/ListFilters'
import { Button, Card, Field, Input, Select } from '../../components/ui'
import { BudgetBar } from '../DashboardPage'
import { download } from './download'
import type { ProjectFinance } from './reportTypes'

/** Budget vs actual and profitability per project (PRD sections 23 and 24). */
export function ProjectFinancePage() {
  const filters = useUrlFilters()
  const projects = useList('/projects')
  const query = new URLSearchParams()
  for (const key of ['from', 'to', 'projectId']) if (filters.get(key)) query.set(key, filters.get(key))
  const rows = useQuery({ queryKey: ['project-finance', query.toString()], queryFn: () => api<ProjectFinance[]>(`/reports/project-finance?${query}`) })
  const list = rows.data ?? []
  const total = list.reduce((t, r) => ({ revenue: t.revenue + r.revenue, cost: t.cost + r.totalCost }), { revenue: 0, cost: 0 })
  const single = filters.get('projectId') ? list[0] : undefined

  return (
    <div className="space-y-6">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <h1 className="text-2xl font-semibold text-slate-900">Project finance</h1>
        <Button variant="secondary" onClick={() => download(`/reports/project-finance?${query}&format=xlsx`, 'project-finance.xlsx')}>Excel</Button>
        <Button variant="secondary" onClick={() => download(`/reports/project-finance?${query}&format=csv`, 'project-finance.csv')}>CSV</Button>
      </div>
      <div className="flex flex-wrap items-end gap-3">
        <Field label="From"><Input type="date" value={filters.get('from')} onChange={(e) => filters.set('from', e.target.value)} /></Field>
        <Field label="To"><Input type="date" value={filters.get('to')} onChange={(e) => filters.set('to', e.target.value)} /></Field>
        <Field label="Project">
          <Select className="w-56" value={filters.get('projectId')} onChange={(e) => filters.set('projectId', e.target.value)}>
            <option value="">All projects</option>
            {projects.map((p) => <option key={p.id} value={p.id}>{p.code} · {p.name}</option>)}
          </Select>
        </Field>
        <p className="pb-2 text-xs text-slate-500">Blank dates cover everything to today. Amounts are before GST.</p>
      </div>

      {single && (
        <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
          <Tile label="Revenue (posted invoices)" value={single.revenue} />
          <Tile label="Cost" value={single.totalCost} note={`Material ₹${money(single.materialCost)} · People ₹${money(single.employeeCost)} · Expenses ₹${money(single.expenseCost)}`} />
          <Tile label="Profit" value={single.profit} note={single.marginPercent == null ? undefined : `${single.marginPercent}% margin`} />
          <Tile label="Budget" value={single.budget ?? 0} note={single.budgetUsedPercent == null ? 'No budget set' : `${single.budgetUsedPercent}% used`} />
        </div>
      )}

      <Card title={rows.data ? `${list.length} ${list.length === 1 ? 'project' : 'projects'} · revenue ₹${money(total.revenue)} · cost ₹${money(total.cost)}` : 'Loading…'}>
        <div className="-mx-5 overflow-x-auto">
          <table className="w-full min-w-[1100px] text-sm">
            <thead className="bg-slate-50 text-left text-xs tracking-wide text-slate-500 uppercase">
              <tr>
                <th className="px-3 py-2 pl-5 font-medium">Project</th>
                <th className="px-3 py-2 text-right font-medium">Revenue</th>
                <th className="px-3 py-2 text-right font-medium">Material</th>
                <th className="px-3 py-2 text-right font-medium">People</th>
                <th className="px-3 py-2 text-right font-medium">Expenses</th>
                <th className="px-3 py-2 text-right font-medium">Total cost</th>
                <th className="px-3 py-2 text-right font-medium">Profit</th>
                <th className="px-3 py-2 text-right font-medium">Margin</th>
                <th className="px-3 py-2 text-right font-medium">Outstanding</th>
                <th className="px-3 py-2 pr-5 text-right font-medium">Budget used</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-slate-100">
              {list.map((p) => (
                <tr key={p.projectId}>
                  <td className="min-w-56 px-3 py-2 pl-5">
                    <button type="button" className="text-left" onClick={() => filters.set('projectId', p.projectId)}>
                      <span className="font-medium text-brand-700">{p.projectCode}</span> <span className="text-slate-500">{p.projectName}</span>
                      {p.customerName && <span className="block text-xs text-slate-500">{p.customerName}</span>}
                    </button>
                  </td>
                  {[p.revenue, p.materialCost, p.employeeCost, p.expenseCost, p.totalCost].map((v, i) => <td key={i} className="px-3 py-2 text-right tabular-nums">{money(v)}</td>)}
                  <td className={`px-3 py-2 text-right tabular-nums ${p.profit < 0 ? 'text-red-700' : ''}`}>{money(p.profit)}</td>
                  <td className="px-3 py-2 text-right tabular-nums">{p.marginPercent == null ? '–' : `${p.marginPercent}%`}</td>
                  <td className="px-3 py-2 text-right tabular-nums">{money(p.outstanding)}</td>
                  <td className="px-3 py-2 pr-5 text-right"><BudgetBar percent={p.budgetUsedPercent} /></td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </Card>
      <p className="text-xs text-slate-500">Material is stock issued to the project less returns, at moving-average cost. People cost comes from timesheets or allocations. Expenses count once approved; vendor bills are counted before GST.</p>
    </div>
  )
}

function Tile({ label, value, note }: { label: string; value: number; note?: string }) {
  return (
    <div className="rounded-lg border border-slate-200 bg-white p-4 shadow-xs">
      <p className="text-xs font-medium tracking-wide text-slate-500 uppercase">{label}</p>
      <p className={`mt-1 text-2xl font-semibold tabular-nums ${value < 0 ? 'text-red-700' : 'text-slate-900'}`}>₹{money(value)}</p>
      {note && <p className="mt-0.5 text-xs text-slate-500">{note}</p>}
    </div>
  )
}
