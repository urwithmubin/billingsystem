import { useQuery } from '@tanstack/react-query'
import { api } from '../../lib/api'
import { useList } from '../../lib/options'
import { money } from '../../lib/format'
import { useUrlFilters } from '../../components/ListFilters'
import { Card, Field, Input, Select, Stat } from '../../components/ui'
import { BudgetBar } from '../DashboardPage'
import { ReportHeader, Totals } from './ReportHeader'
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

  const project = projects.find((p) => p.id === filters.get('projectId'))

  return (
    <div className="space-y-6">
      <ReportHeader title="Project finance" path={`/reports/project-finance?${query}`} fileName="project-finance" endsToday scope={project && `Project: ${project.code}, ${project.name}`} />
      <div className="filter-bar">
        <Field label="From"><Input type="date" value={filters.get('from')} onChange={(e) => filters.set('from', e.target.value)} /></Field>
        <Field label="To"><Input type="date" value={filters.get('to')} onChange={(e) => filters.set('to', e.target.value)} /></Field>
        <Field label="Project">
          <Select className="w-56" value={filters.get('projectId')} onChange={(e) => filters.set('projectId', e.target.value)}>
            <option value="">All projects</option>
            {projects.map((p) => <option key={p.id} value={p.id}>{p.code} · {p.name}</option>)}
          </Select>
        </Field>
        <p className="pb-2 text-xs text-muted">Blank dates cover everything to today. Amounts are before GST.</p>
      </div>

      {single && (
        <div className="stat-strip sm:grid-cols-2 xl:grid-cols-4">
          <Stat label="Revenue (posted invoices)" value={`₹${money(single.revenue)}`} />
          <Stat label="Cost" value={`₹${money(single.totalCost)}`} note={`Material ₹${money(single.materialCost)}, people ₹${money(single.employeeCost)}, expenses ₹${money(single.expenseCost)}`} />
          <Stat label="Profit" value={`₹${money(single.profit)}`} tone={single.profit < 0 ? 'bad' : undefined} note={single.marginPercent == null ? undefined : `${single.marginPercent}% margin`} />
          <Stat label="Budget" value={`₹${money(single.budget ?? 0)}`} note={single.budgetUsedPercent == null ? 'No budget set' : `${single.budgetUsedPercent}% used`} />
        </div>
      )}

      <Card title={rows.data ? `${list.length} ${list.length === 1 ? 'project' : 'projects'}` : 'Projects'}
        actions={rows.data && <Totals bare cells={[['Revenue', `₹${money(total.revenue)}`], ['Cost', `₹${money(total.cost)}`]]} />}>
        <div className="relative -mx-5 overflow-x-auto first:-mt-5 last:-mb-5">
          <table className="w-full min-w-[1100px] text-sm">
            <thead className="table-head">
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
            <tbody className="divide-y divide-rule">
              {list.map((p) => (
                <tr key={p.projectId}>
                  <td className="min-w-56 px-3 py-2 pl-5">
                    <button type="button" className="text-left" onClick={() => filters.set('projectId', p.projectId)}>
                      <span className="link">{p.projectCode}</span> <span className="text-muted">{p.projectName}</span>
                      {p.customerName && <span className="block text-xs text-muted">{p.customerName}</span>}
                    </button>
                  </td>
                  {[p.revenue, p.materialCost, p.employeeCost, p.expenseCost, p.totalCost].map((v, i) => <td key={i} className="px-3 py-2 text-right tabular-nums">{money(v)}</td>)}
                  <td className={`px-3 py-2 text-right tabular-nums ${p.profit < 0 ? 'text-bad' : ''}`}>{money(p.profit)}</td>
                  <td className="px-3 py-2 text-right tabular-nums">{p.marginPercent == null ? '–' : `${p.marginPercent}%`}</td>
                  <td className="px-3 py-2 text-right tabular-nums">{money(p.outstanding)}</td>
                  <td className="px-3 py-2 pr-5 text-right"><BudgetBar percent={p.budgetUsedPercent} /></td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </Card>
      <p className="text-xs text-muted">Material is stock issued to the project less returns, at moving-average cost. People cost comes from timesheets or allocations. Expenses count once approved; vendor bills are counted before GST.</p>
    </div>
  )
}
