import { useState } from 'react'
import { Link } from 'react-router-dom'
import { useAccess } from '../../lib/access'
import { useSubscription } from '../../lib/subscription'
import { Icon, type IconName } from '../../components/Icon'
import { PageHeader, SearchInput } from '../../components/ui'

type Report = { name: string; to: string; category: string; about: string; permissions: string[]; feature?: string }

const reportsView = ['reports.view']
const books = ['finance.view']
const categories = ['Financial statements', 'Books of account', 'Sales', 'Receivables', 'Purchases & expenses', 'Projects & timesheets', 'Taxes', 'Inventory'] as const

/** Every report the app has, grouped the way the Reports Center lists them. */
const reports: Report[] = [
  { name: 'Profit and loss', to: '/finance/profit-loss', category: 'Financial statements', about: 'Income less costs for a period, beside the year before.', permissions: books, feature: 'reports' },
  { name: 'Balance sheet', to: '/finance/balance-sheet', category: 'Financial statements', about: 'What the business owns and owes on a day.', permissions: books, feature: 'reports' },
  { name: 'Cash flow', to: '/finance/cash-flow', category: 'Financial statements', about: 'Where money in cash and bank came from and went.', permissions: books, feature: 'reports' },
  { name: 'Day book', to: '/finance/day-book', category: 'Books of account', about: 'Every entry of a day or period with its debits and credits.', permissions: books, feature: 'reports' },
  { name: 'Ledgers', to: '/finance/ledgers', category: 'Books of account', about: 'Entries of any account with a running balance.', permissions: books, feature: 'reports' },
  { name: 'Trial balance', to: '/finance/trial-balance', category: 'Books of account', about: 'Opening balance, movement and closing balance of every account.', permissions: books, feature: 'reports' },
  { name: 'Bank reconciliation', to: '/finance/reconciliation', category: 'Books of account', about: 'Entries that have not reached the bank yet.', permissions: books, feature: 'reports' },
  { name: 'Invoice register', to: '/reports/registers?tab=invoices', category: 'Sales', about: 'Every invoice in a period with taxable value, tax and net.', permissions: ['reports.view', 'sales.view'], feature: 'reports' },
  { name: 'Receipt register', to: '/reports/registers?tab=receipts', category: 'Sales', about: 'Payments received in a period by customer and mode.', permissions: ['reports.view', 'sales.view'], feature: 'reports' },
  { name: 'Customer statement', to: '/reports/statements', category: 'Sales', about: 'Invoices, receipts and credit notes for one customer with a running balance.', permissions: ['reports.view', 'sales.view'], feature: 'reports' },
  { name: 'Receivables ageing', to: '/sales/receivables', category: 'Receivables', about: 'What each customer owes, split by how overdue it is.', permissions: ['sales.view', 'sales.receipts.manage', 'reports.view'], feature: 'sales' },
  { name: 'Expense register', to: '/reports/registers?tab=expenses', category: 'Purchases & expenses', about: 'Every expense and bill in a period.', permissions: ['reports.view', 'expenses.view'], feature: 'reports' },
  { name: 'Vendor summary', to: '/reports/vendors', category: 'Purchases & expenses', about: 'Bills, tax deducted, paid and awaiting payment by vendor.', permissions: reportsView, feature: 'reports' },
  { name: 'Vendor statement', to: '/reports/statements?party=vendor', category: 'Purchases & expenses', about: 'Bills and payments for one vendor with a running balance.', permissions: ['reports.view', 'expenses.view'], feature: 'reports' },
  { name: 'Employee statement', to: '/reports/statements?party=employee', category: 'Purchases & expenses', about: 'Claims, advances and payments for one employee with a running balance.', permissions: reportsView, feature: 'reports' },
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
      className={`flex w-full items-center gap-2.5 rounded-control px-2.5 py-1.5 text-left text-sm transition-colors ${view === key ? 'bg-accent-50 font-medium text-accent-700' : 'text-ink-2 hover:bg-well'}`}>
      <Icon name={icon} className="size-4 shrink-0 text-muted" />
      <span className="flex-1 truncate">{label}</span>
      {count !== undefined && <span className="text-xs text-muted">{count}</span>}
    </button>
  )

  return (
    <div className="space-y-6">
      <PageHeader title="Reports Center" actions={<SearchInput placeholder="Search reports" value={term} onChange={(e) => setTerm(e.target.value)} />} />
      <div className="grid gap-5 md:grid-cols-[250px_minmax(0,1fr)]">
        <aside className="h-fit space-y-4 rounded-card border border-rule bg-surface p-2.5 shadow-card md:sticky md:top-20">
          <div className="space-y-0.5">
            {side('all', 'Home', 'home', visible.length)}
            {side('favourites', 'Favourites', 'star', visible.filter((r) => favourites.includes(r.to)).length)}
            {can('reports.view') && (
              <Link to="/reports/schedules" className="flex items-center gap-2.5 rounded-control px-2.5 py-1.5 text-sm text-ink-2 transition-colors hover:bg-well">
                <Icon name="calendar" className="size-4 shrink-0 text-muted" /> Scheduled reports
              </Link>
            )}
          </div>
          <div>
            <p className="px-2.5 pb-1 text-xs font-medium text-muted">Report category</p>
            <div className="space-y-0.5">
              {categories.map((c) => {
                const count = visible.filter((r) => r.category === c).length
                return count ? side(c, c, 'folder', count) : null
              })}
            </div>
          </div>
        </aside>
        <section className="min-w-0 rounded-card border border-rule bg-surface shadow-card">
          <header className="flex items-center gap-2 border-b border-rule px-5 py-3.5">
            <h2 className="text-base font-semibold text-ink">{title}</h2>
            <span className="rounded bg-well px-2 py-0.5 text-xs font-medium text-ink-2">{shown.length}</span>
          </header>
          <table className="w-full text-sm">
            <thead className="table-head">
              <tr>
                <th className="py-2.5 pr-3 pl-5 font-medium">Report name</th>
                <th className="hidden px-3 py-2.5 font-medium sm:table-cell">Category</th>
                <th className="hidden px-3 py-2.5 font-medium lg:table-cell">What it shows</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-rule">
              {shown.map((r) => {
                const starred = favourites.includes(r.to)
                return (
                  <tr key={r.to} className="hover:bg-sunken">
                    <td className="py-2.5 pr-3 pl-5">
                      <span className="flex items-center gap-2">
                        <button type="button" onClick={() => toggle(r.to)} aria-pressed={starred} aria-label={`${starred ? 'Remove' : 'Add'} ${r.name} ${starred ? 'from' : 'to'} favourites`}
                          className={`grid size-8 place-items-center rounded-control transition-colors ${starred ? 'text-fill-warn' : 'text-faint hover:text-fill-warn'}`}>
                          <svg viewBox="0 0 24 24" className="size-4" fill={starred ? 'currentColor' : 'none'} stroke="currentColor" strokeWidth={1.75} strokeLinejoin="round" aria-hidden="true">
                            <path d="m12 3 2.8 5.7 6.2.9-4.5 4.4 1 6.2-5.5-2.9-5.5 2.9 1-6.2L3 9.6l6.2-.9z" />
                          </svg>
                        </button>
                        <Link to={r.to} className="link">{r.name}</Link>
                      </span>
                    </td>
                    <td className="hidden px-3 py-2.5 text-ink-2 sm:table-cell">{r.category}</td>
                    <td className="hidden px-3 py-2.5 text-muted lg:table-cell">{r.about}</td>
                  </tr>
                )
              })}
              {shown.length === 0 && (
                <tr><td colSpan={3} className="px-5 py-10 text-center text-muted">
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
