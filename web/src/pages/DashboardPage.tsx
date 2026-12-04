import { useQuery } from '@tanstack/react-query'
import { Link, useNavigate } from 'react-router-dom'
import { api } from '../lib/api'
import { useAuth } from '../lib/auth'
import { useAccess } from '../lib/access'
import { money } from '../lib/format'
import { Card } from '../components/ui'
import { MonthBars } from '../components/MonthBars'
import { NotificationList, useNotifications } from '../components/Notifications'
import type { ProjectFinance } from './reports/reportTypes'
import { FinanceDashboard, StoreDashboard } from './DashboardViews'
import { useUrlFilters } from '../components/ListFilters'
import { Button } from '../components/ui'
import { SavedViews } from '../components/SavedViews'

type Dashboard = {
  outstanding: number; overdue: number; overdueCount: number; billedThisMonth: number; receivedThisMonth: number; spentThisMonth: number
  awaitingPayment: number; awaitingPaymentCount: number; lowStockCount: number
  trend: { month: string; revenue: number; materialCost: number; employeeCost: number; expenseCost: number; totalCost: number }[]
  projects: ProjectFinance[]
}

// Categorical slots 1 and 2 of the validated chart palette (run through the dataviz validator: all checks pass on white).
const REVENUE = '#257de0'
const COST = '#eb6834'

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
      <div>
        <h1 className="text-2xl font-semibold text-slate-900">Welcome, {user?.displayName}</h1>
        <p className="text-sm text-slate-500">{insight ? 'Figures cover the companies you have access to. Revenue and cost are before GST.' : 'Here is what needs your attention.'}</p>
      </div>

      {(available.length > 1 || insight) && (
        <div className="flex flex-wrap items-center justify-between gap-2">
          <div className="flex flex-wrap gap-2">
            {available.length > 1 && available.map(([k, label]) => <Button key={k} variant={k === view ? 'primary' : 'secondary'} onClick={() => filters.set('view', k)}>{label}</Button>)}
          </div>
          {insight && <div className="flex flex-wrap gap-2"><SavedViews page="dashboard" /></div>}
        </div>
      )}
      {view === 'finance' && <FinanceDashboard />}
      {view === 'store' && <StoreDashboard />}
      {view === '' && <>

      {insight && (
        <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
          <Kpi label="Receivables outstanding" value={d && `₹${money(d.outstanding)}`} to="/sales/receivables" />
          <Kpi label="Overdue" value={d && `₹${money(d.overdue)}`} note={d && `${d.overdueCount} invoices`} to="/sales/invoices?overdue=true" warn={!!d?.overdueCount} />
          <Kpi label="Billed this month" value={d && `₹${money(d.billedThisMonth)}`} note={d && `₹${money(d.receivedThisMonth)} received`} to="/sales/invoices" />
          <Kpi label="Approved, not yet paid" value={d && `₹${money(d.awaitingPayment)}`} note={d && `${d.awaitingPaymentCount} payments · ₹${money(d.spentThisMonth)} spent this month`} to="/expenses?status=3" />
        </div>
      )}

      <div className={`grid gap-6 ${insight ? 'lg:grid-cols-[1fr_340px]' : ''}`}>
        {insight && (
          <Card>
            {d ? (
              <MonthBars
                title="Revenue and cost, last 6 months"
                months={d.trend.map((t) => t.month)}
                series={[{ key: 'revenue', label: 'Revenue', color: REVENUE }, { key: 'cost', label: 'Cost', color: COST }]}
                values={{ revenue: d.trend.map((t) => t.revenue), cost: d.trend.map((t) => t.totalCost) }}
              />
            ) : <p className="text-sm text-slate-500">Loading…</p>}
          </Card>
        )}
        <Card title="Needs attention">
          <NotificationList items={notes.data ?? []} />
        </Card>
      </div>

      {insight && (
        <Card title="Projects" actions={<Link to="/reports/projects" className="text-sm font-medium text-brand-700 hover:underline">Project finance →</Link>}>
          {d && d.projects.length === 0 ? <p className="text-sm text-slate-500">No project revenue or cost yet.</p> : (
            <div className="-mx-5 overflow-x-auto">
              <table className="w-full min-w-[640px] text-sm">
                <thead className="bg-slate-50 text-left text-xs tracking-wide text-slate-500 uppercase">
                  <tr>
                    <th className="px-3 py-2 pl-5 font-medium">Project</th>
                    <th className="px-3 py-2 text-right font-medium">Revenue</th>
                    <th className="px-3 py-2 text-right font-medium">Cost</th>
                    <th className="px-3 py-2 text-right font-medium">Profit</th>
                    <th className="px-3 py-2 text-right font-medium">Margin</th>
                    <th className="px-3 py-2 pr-5 text-right font-medium">Budget used</th>
                  </tr>
                </thead>
                <tbody className="divide-y divide-slate-100">
                  {d?.projects.map((p) => (
                    <tr key={p.projectId} className="cursor-pointer hover:bg-slate-50" onClick={() => navigate(`/reports/projects?projectId=${p.projectId}`)}>
                      <td className="px-3 py-2 pl-5"><span className="font-medium">{p.projectCode}</span> <span className="text-slate-500">{p.projectName}</span></td>
                      <td className="px-3 py-2 text-right tabular-nums">{money(p.revenue)}</td>
                      <td className="px-3 py-2 text-right tabular-nums">{money(p.totalCost)}</td>
                      <td className={`px-3 py-2 text-right tabular-nums ${p.profit < 0 ? 'text-red-700' : ''}`}>{money(p.profit)}</td>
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
        <p className="text-sm text-slate-600">{d.lowStockCount === 1 ? '1 material is' : `${d.lowStockCount} materials are`} below reorder level. <Link className="text-brand-700 hover:underline" to="/store/stock">Stock on hand →</Link></p>
      )}
      </>}
    </div>
  )
}

export function BudgetBar({ percent }: { percent: number | null }) {
  if (percent == null) return <span className="text-slate-400">no budget</span>
  const over = percent > 100
  return (
    <span className="inline-flex items-center gap-2">
      <span className="h-1.5 w-20 overflow-hidden rounded-full bg-slate-200">
        <span className={`block h-full rounded-full ${over ? 'bg-red-600' : percent > 85 ? 'bg-amber-500' : 'bg-slate-500'}`} style={{ width: `${Math.min(100, percent)}%` }} />
      </span>
      <span className={`tabular-nums ${over ? 'font-medium text-red-700' : ''}`}>{percent}%{over && ' ⚠'}</span>
    </span>
  )
}

function Kpi({ label, value, note, to, warn }: { label: string; value: string | undefined; note?: string; to: string; warn?: boolean }) {
  return (
    <Link to={to} className="rounded-lg border border-slate-200 bg-white p-4 shadow-xs hover:border-brand-500">
      <p className="text-xs font-medium tracking-wide text-slate-500 uppercase">{label}</p>
      <p className={`mt-1 text-2xl font-semibold tabular-nums ${warn ? 'text-red-700' : 'text-slate-900'}`}>{value ?? '–'}</p>
      {note && <p className="mt-0.5 text-xs text-slate-500">{note}</p>}
    </Link>
  )
}
