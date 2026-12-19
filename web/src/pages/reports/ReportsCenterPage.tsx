import { useState } from 'react'
import { Link } from 'react-router-dom'
import { useAccess } from '../../lib/access'
import { useSubscription } from '../../lib/subscription'
import { Icon, type IconName } from '../../components/Icon'

type Report = { name: string; to: string; category: string; about: string; permissions: string[]; feature?: string }

const reportsView = ['reports.view']
const categories = ['Sales', 'Receivables', 'Purchases & expenses', 'Projects & timesheets', 'Taxes', 'Inventory'] as const

/** Every report the app has, grouped the way the Reports Center lists them. */
const reports: Report[] = [
  { name: 'Invoice register', to: '/reports/registers?tab=invoices', category: 'Sales', about: 'Every invoice in a period with taxable value, tax and net.', permissions: ['reports.view', 'sales.view'], feature: 'reports' },
  { name: 'Receipt register', to: '/reports/registers?tab=receipts', category: 'Sales', about: 'Payments received in a period by customer and mode.', permissions: ['reports.view', 'sales.view'], feature: 'reports' },
  { name: 'Customer statement', to: '/reports/statements', category: 'Sales', about: 'Invoices, receipts and credit notes for one customer with a running balance.', permissions: ['reports.view', 'sales.view'], feature: 'reports' },
  { name: 'Receivables ageing', to: '/sales/receivables', category: 'Receivables', about: 'What each customer owes, split by how overdue it is.', permissions: ['sales.view', 'sales.receipts.manage', 'reports.view'], feature: 'sales' },
  { name: 'Expense register', to: '/reports/registers?tab=expenses', category: 'Purchases & expenses', about: 'Every expense and bill in a period.', permissions: ['reports.view', 'expenses.view'], feature: 'reports' },
  { name: 'Vendor summary', to: '/reports/vendors', category: 'Purchases & expenses', about: 'Bills, tax deducted, paid and awaiting payment by vendor.', permissions: reportsView, feature: 'reports' },
  { name: 'Vendor statement', to: '/reports/statements?party=vendor', category: 'Purchases & expenses', about: 'Bills and payments for one vendor with a running balance.', permissions: ['reports.view', 'expenses.view'], feature: 'reports' },
  { name: 'Travel & claims', to: '/reports/claims', category: 'Purchases & expenses', about: 'Travel requests, advances and reimbursements by employee.', permissions: ['reports.view', 'expenses.view'], feature: 'reports' },
  { name: 'Project finance', to: '/reports/projects', category: 'Projects & timesheets', about: 'Revenue, cost, profit and budget use for each project.', permissions: reportsView, feature: 'reports' },
  { name: 'Project employee cost', to: '/people/cost', category: 'Projects & timesheets', about: 'Employee cost booked to each project from timesheets and allocations.', permissions: ['employees.view', 'employees.manage', 'reports.view'], feature: 'reports' },
  { name: 'Tax summary', to: '/reports/tax', category: 'Taxes', about: 'Output tax, input tax and deductions for a period.', permissions: reportsView, feature: 'reports' },
  { name: 'Stock on hand', to: '/store/stock', category: 'Inventory', about: 'Quantity and value of each material in each store.', permissions: ['store.view', 'store.manage'], feature: 'store' },
  { name: 'Stock ledger', to: '/store/ledger', category: 'Inventory', about: 'Every stock movement with running quantity.', permissions: ['store.view', 'store.manage'], feature: 'store' },
]

const FAVOURITES = 'reports.favourites'
const readFavourites = (): string[] => {
  try { return JSON.parse(localStorage.getItem(FAVOURITES) ?? '[]') } catch { return [] }
}

type View = 'all' | 'favourites' | (typeof categories)[number]

/** Reports Center: one place to find, search and star every report. */
export function ReportsCenterPage() {
  const { can } = useAccess()
  const { includes } = useSubscription()
  const [view, setView] = useState<View>('all')
  const [term, setTerm] = useState('')
  const [favourites, setFavourites] = useState(readFavourites)

  const visible = reports.filter((r) => includes(r.feature) && can(...r.permissions))
  const shown = visible.filter((r) =>
    (view === 'all' || (view === 'favourites' ? favourites.includes(r.to) : r.category === view)) &&
    (!term || `${r.name} ${r.category} ${r.about}`.toLowerCase().includes(term.toLowerCase())))
  const toggle = (to: string) => {
    const next = favourites.includes(to) ? favourites.filter((f) => f !== to) : [...favourites, to]
    setFavourites(next)
    try { localStorage.setItem(FAVOURITES, JSON.stringify(next)) } catch { /* private mode: keep for this visit */ }
  }
  const title = view === 'all' ? 'All reports' : view === 'favourites' ? 'Favourites' : view

  const side = (key: View, label: string, icon: IconName, count?: number) => (
    <button key={key} type="button" onClick={() => setView(key)} aria-pressed={view === key}
      className={`flex w-full items-center gap-2.5 rounded-md px-2.5 py-1.5 text-left text-sm transition-colors ${view === key ? 'bg-accent-50 font-medium text-accent-700' : 'text-slate-700 hover:bg-slate-100'}`}>
      <Icon name={icon} className="size-4 shrink-0 text-slate-500" />
      <span className="flex-1 truncate">{label}</span>
      {count !== undefined && <span className="text-xs text-slate-400">{count}</span>}
    </button>
  )

  return (
    <div className="space-y-5">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <h1 className="text-2xl font-semibold text-slate-900">Reports Center</h1>
        <label className="relative w-full max-w-xs">
          <span className="sr-only">Search reports</span>
          <Icon name="search" className="pointer-events-none absolute top-1/2 left-3 size-4 -translate-y-1/2 text-slate-400" />
          <input value={term} onChange={(e) => setTerm(e.target.value)} placeholder="Search reports"
            className="w-full rounded-md border border-slate-200 bg-white py-2 pr-3 pl-9 text-sm focus:border-accent-500 focus:ring-2 focus:ring-accent-100 focus:outline-none" />
        </label>
      </div>
      <div className="grid gap-5 md:grid-cols-[250px_1fr]">
        <aside className="h-fit space-y-4 rounded-lg border border-slate-200 bg-white p-2.5 shadow-xs md:sticky md:top-20">
          <div className="space-y-0.5">
            {side('all', 'Home', 'home', visible.length)}
            {side('favourites', 'Favourites', 'star', visible.filter((r) => favourites.includes(r.to)).length)}
            {can('reports.view') && (
              <Link to="/reports/schedules" className="flex items-center gap-2.5 rounded-md px-2.5 py-1.5 text-sm text-slate-700 transition-colors hover:bg-slate-100">
                <Icon name="calendar" className="size-4 shrink-0 text-slate-500" /> Scheduled reports
              </Link>
            )}
          </div>
          <div>
            <p className="px-2.5 pb-1 text-[11px] font-semibold tracking-wider text-slate-400 uppercase">Report category</p>
            <div className="space-y-0.5">
              {categories.map((c) => {
                const count = visible.filter((r) => r.category === c).length
                return count ? side(c, c, 'folder', count) : null
              })}
            </div>
          </div>
        </aside>
        <section className="min-w-0 rounded-lg border border-slate-200 bg-white shadow-xs">
          <header className="flex items-center gap-2 border-b border-slate-200 px-5 py-3.5">
            <h2 className="text-base font-semibold text-slate-900">{title}</h2>
            <span className="rounded-full bg-slate-100 px-2 py-0.5 text-xs font-medium text-slate-600">{shown.length}</span>
          </header>
          <table className="w-full text-sm">
            <thead className="bg-slate-50 text-left text-xs tracking-wide text-slate-500 uppercase">
              <tr>
                <th className="py-2.5 pr-3 pl-5 font-medium">Report name</th>
                <th className="hidden px-3 py-2.5 font-medium sm:table-cell">Category</th>
                <th className="hidden px-3 py-2.5 font-medium lg:table-cell">What it shows</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-slate-100">
              {shown.map((r) => {
                const starred = favourites.includes(r.to)
                return (
                  <tr key={r.to} className="group hover:bg-slate-50">
                    <td className="py-2.5 pr-3 pl-5">
                      <span className="flex items-center gap-2">
                        <button type="button" onClick={() => toggle(r.to)} aria-pressed={starred} aria-label={`${starred ? 'Remove' : 'Add'} ${r.name} ${starred ? 'from' : 'to'} favourites`}
                          className={`rounded p-0.5 transition ${starred ? 'text-amber-500' : 'text-slate-300 hover:text-amber-500'}`}>
                          <svg viewBox="0 0 24 24" className="size-4" fill={starred ? 'currentColor' : 'none'} stroke="currentColor" strokeWidth={1.75} strokeLinejoin="round" aria-hidden="true">
                            <path d="m12 3 2.8 5.7 6.2.9-4.5 4.4 1 6.2-5.5-2.9-5.5 2.9 1-6.2L3 9.6l6.2-.9z" />
                          </svg>
                        </button>
                        <Link to={r.to} className="font-medium text-accent-600 hover:underline">{r.name}</Link>
                      </span>
                    </td>
                    <td className="hidden px-3 py-2.5 text-slate-600 sm:table-cell">{r.category}</td>
                    <td className="hidden px-3 py-2.5 text-slate-500 lg:table-cell">{r.about}</td>
                  </tr>
                )
              })}
              {shown.length === 0 && (
                <tr><td colSpan={3} className="px-5 py-10 text-center text-slate-500">
                  {view === 'favourites' && !term ? 'Star a report to keep it here.' : 'No reports match.'}
                </td></tr>
              )}
            </tbody>
          </table>
        </section>
      </div>
    </div>
  )
}
