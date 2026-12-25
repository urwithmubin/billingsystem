import { useQuery } from '@tanstack/react-query'
import { Link, useNavigate } from 'react-router-dom'
import { api } from '../lib/api'
import { useAuth } from '../lib/auth'
import { useAccess } from '../lib/access'
import { money } from '../lib/format'
import { Card, PageHeader, Stat, Tabs } from '../components/ui'
import { MonthBars } from '../components/MonthBars'
import { NotificationList, useNotifications } from '../components/Notifications'
import type { ProjectFinance } from './reports/reportTypes'
import { FinanceDashboard, StoreDashboard } from './DashboardViews'
import { useUrlFilters } from '../components/ListFilters'
import { SavedViews } from '../components/SavedViews'

type Dashboard = {
  outstanding: number; overdue: number; overdueCount: number; billedThisMonth: number; receivedThisMonth: number; spentThisMonth: number
  awaitingPayment: number; awaitingPaymentCount: number; lowStockCount: number
  trend: { month: string; revenue: number; materialCost: number; employeeCost: number; expenseCost: number; totalCost: number }[]
  projects: ProjectFinance[]
}

export function DashboardPage() {
  const { user } = useAuth()
  const { can, ready } = useAccess()
  const navigate = useNavigate()
  const insight = can('reports.view')
  const filters = useUrlFilters()
  const views = [['', 'Management', insight], ['finance', 'Finance', insight], ['store', 'Store', can('store.view', 'reports.view')]] as const
  const available = views.filter(([, , ok]) => ok)
  const view = available.some(([k]) => k === filters.get('view')) ? filters.get('view') : ''
  const data = useQuery({ queryKey: ['dashboard'], queryFn: () => api<Dashboard>('/dashboard'), enabled: ready && insight && view === '' })
  const notes = useNotifications()
  const d = data.data

  return (
    <div className="space-y-6">
      <PageHeader title={`Welcome, ${user?.displayName}`}
        subtitle={insight ? 'Figures cover the companies you have access to. Revenue and cost are before GST.' : 'Here is what needs your attention.'}
        actions={insight && <SavedViews page="dashboard" />} />
      {available.length > 1 && <Tabs label="Dashboard" value={view} onChange={(k) => filters.set('view', k)} items={available.map(([k, label]) => [k, label] as const)} />}
      {view === 'finance' && <FinanceDashboard />}
      {view === 'store' && <StoreDashboard />}
      {view === '' && <>

      {insight && (
        <div className="stat-strip sm:grid-cols-2 xl:grid-cols-4">
          <Stat label="Receivables outstanding" value={d && `₹${money(d.outstanding)}`} to="/sales/receivables" />
          <Stat label="Overdue" value={d && `₹${money(d.overdue)}`} note={d && `${d.overdueCount} invoices`} to="/sales/invoices?overdue=true" tone={d?.overdueCount ? 'bad' : undefined} />
          <Stat label="Billed this month" value={d && `₹${money(d.billedThisMonth)}`} note={d && `₹${money(d.receivedThisMonth)} received`} to="/sales/invoices" />
          <Stat label="Approved, not yet paid" value={d && `₹${money(d.awaitingPayment)}`} note={d && `${d.awaitingPaymentCount} payments, ₹${money(d.spentThisMonth)} spent this month`} to="/expenses?status=3" />
        </div>
      )}

      <div className={`grid gap-6 ${insight ? 'xl:grid-cols-[minmax(0,1fr)_360px]' : ''}`}>
        {insight && (
          <Card>
            {d ? (
              <MonthBars
                title="Revenue and cost, last 6 months"
                months={d.trend.map((t) => t.month)}
                series={[{ key: 'revenue', label: 'Revenue', color: 'var(--color-series-1)' }, { key: 'cost', label: 'Cost', color: 'var(--color-series-2)' }]}
                values={{ revenue: d.trend.map((t) => t.revenue), cost: d.trend.map((t) => t.totalCost) }}
              />
            ) : <span role="status" aria-label="Loading" className="skeleton h-64" />}
          </Card>
        )}
        <Card title="Needs attention">
          <NotificationList items={notes.data ?? []} />
        </Card>
      </div>

      {insight && (
        <Card title="Projects" actions={<Link to="/reports/projects" className="text-sm link">Open project finance</Link>}>
          {d && d.projects.length === 0 ? <p className="text-sm text-muted">No project revenue or cost yet.</p> : (
            <div className="relative -mx-5 overflow-x-auto first:-mt-5 last:-mb-5">
              <table className="w-full min-w-[640px] text-sm">
                <thead className="table-head">
                  <tr>
                    <th className="px-3 py-2 pl-5 font-medium">Project</th>
                    <th className="px-3 py-2 text-right font-medium">Revenue</th>
                    <th className="px-3 py-2 text-right font-medium">Cost</th>
                    <th className="px-3 py-2 text-right font-medium">Profit</th>
                    <th className="px-3 py-2 text-right font-medium">Margin</th>
                    <th className="px-3 py-2 pr-5 text-right font-medium">Budget used</th>
                  </tr>
                </thead>
                <tbody className="divide-y divide-rule">
                  {d?.projects.map((p) => (
                    <tr key={p.projectId} className="row-link" onClick={() => navigate(`/reports/projects?projectId=${p.projectId}`)}>
                      <td className="px-3 py-2 pl-5"><Link to={`/reports/projects?projectId=${p.projectId}`} className="link" onClick={(e) => e.stopPropagation()}>{p.projectCode}</Link> <span className="text-muted">{p.projectName}</span></td>
                      <td className="px-3 py-2 text-right tabular-nums">{money(p.revenue)}</td>
                      <td className="px-3 py-2 text-right tabular-nums">{money(p.totalCost)}</td>
                      <td className={`px-3 py-2 text-right tabular-nums ${p.profit < 0 ? 'text-bad' : ''}`}>{money(p.profit)}</td>
                      <td className="px-3 py-2 text-right tabular-nums">{p.marginPercent == null ? '–' : `${p.marginPercent}%`}</td>
                      <td className="px-3 py-2 pr-5 text-right"><BudgetBar percent={p.budgetUsedPercent} /></td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </Card>
      )}

      {insight && d && d.lowStockCount > 0 && (
        <p className="text-sm text-ink-2">{d.lowStockCount === 1 ? '1 material is' : `${d.lowStockCount} materials are`} below reorder level. <Link className="link" to="/store/stock">See stock on hand</Link></p>
      )}
      </>}
    </div>
  )
}

export function BudgetBar({ percent }: { percent: number | null }) {
  if (percent == null) return <span className="text-muted">no budget</span>
  const over = percent > 100
  return (
    <span className="inline-flex items-center gap-2">
      <span className="h-1.5 w-20 overflow-hidden rounded-full bg-well">
        <span className={`block h-full rounded-full ${over ? 'bg-fill-bad' : percent > 85 ? 'bg-fill-warn' : 'bg-fill-calm'}`} style={{ width: `${Math.min(100, percent)}%` }} />
      </span>
      <span className={`tabular-nums ${over ? 'font-medium text-bad' : ''}`}>{percent}%{over && ' (over)'}</span>
    </span>
  )
}
