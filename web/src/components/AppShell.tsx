import { useState } from 'react'
import { Link, NavLink, Outlet } from 'react-router-dom'
import { useAuth } from '../lib/auth'
import { useAccess } from '../lib/access'
import { Button } from './ui'
import { NotificationBell } from './Notifications'

// Modules from PRD section 5. Items without a route are shown as upcoming so the navigation shape is settled early.
type NavItem = { label: string; to?: string; permissions?: string[] }
const platformNavigation: { section: string; items: NavItem[] }[] = [{ section: 'Platform', items: [{ label: 'Tenants', to: '/' }] }]
const navigation: { section: string; items: NavItem[] }[] = [
  { section: 'Overview', items: [{ label: 'Dashboard', to: '/' }, { label: 'My approvals', to: '/approvals' }] },
  {
    section: 'Setup',
    items: [
      { label: 'Companies & branches', to: '/companies', permissions: ['setup.companies.view', 'setup.companies.manage'] },
      { label: 'Users', to: '/setup/users', permissions: ['setup.users.view', 'setup.users.manage'] },
      { label: 'Roles', to: '/setup/roles', permissions: ['setup.users.view', 'setup.users.manage'] },
      { label: 'Numbering', to: '/setup/numbering', permissions: ['setup.numbering.manage'] },
      { label: 'Approval levels', to: '/setup/approvals', permissions: ['setup.workflow.manage'] },
      { label: 'Audit trail', to: '/setup/audit', permissions: ['audit.view'] },
      { label: 'E-mail log', to: '/setup/emails', permissions: ['audit.view'] },
    ],
  },
  {
    section: 'Masters',
    items: [
      { label: 'Customers', to: '/masters/customers', permissions: ['masters.view', 'masters.manage'] },
      { label: 'Vendors', to: '/masters/vendors', permissions: ['masters.view', 'masters.manage'] },
      { label: 'Materials', to: '/masters/materials', permissions: ['masters.view', 'masters.manage'] },
      { label: 'Material types', to: '/masters/material-types', permissions: ['masters.view', 'masters.manage'] },
      { label: 'Material subtypes', to: '/masters/material-subtypes', permissions: ['masters.view', 'masters.manage'] },
      { label: 'Brands', to: '/masters/brands', permissions: ['masters.view', 'masters.manage'] },
      { label: 'Services', to: '/masters/services', permissions: ['masters.view', 'masters.manage'] },
      { label: 'Service categories', to: '/masters/service-categories', permissions: ['masters.view', 'masters.manage'] },
      { label: 'Service subcategories', to: '/masters/service-subcategories', permissions: ['masters.view', 'masters.manage'] },
      { label: 'Units of measure', to: '/masters/uoms', permissions: ['masters.view', 'masters.manage'] },
      { label: 'Tax additions', to: '/masters/tax-additions', permissions: ['masters.view', 'masters.manage'] },
      { label: 'Tax deductions', to: '/masters/tax-deductions', permissions: ['masters.view', 'masters.manage'] },
      { label: 'Tax categories', to: '/masters/tax-categories', permissions: ['masters.view', 'masters.manage'] },
    ],
  },
  {
    section: 'Projects',
    items: [
      { label: 'Projects', to: '/masters/projects', permissions: ['projects.view', 'projects.manage'] },
      { label: 'Cost centers', to: '/masters/cost-centers', permissions: ['projects.view', 'projects.manage'] },
    ],
  },
  {
    section: 'Store',
    items: [
      { label: 'Stock on hand', to: '/store/stock', permissions: ['store.view', 'store.manage'] },
      { label: 'Transactions', to: '/store/documents', permissions: ['store.view', 'store.manage'] },
      { label: 'Stock ledger', to: '/store/ledger', permissions: ['store.view', 'store.manage'] },
      { label: 'Stores', to: '/masters/stores', permissions: ['store.view', 'store.manage'] },
    ],
  },
  {
    section: 'Sales',
    items: [
      { label: 'Invoices', to: '/sales/invoices', permissions: ['sales.view', 'sales.invoices.manage', 'sales.invoices.approve'] },
      { label: 'Recurring invoices', to: '/sales/recurring', permissions: ['sales.invoices.manage'] },
      { label: 'Credit notes', to: '/sales/credit-notes', permissions: ['sales.view', 'sales.invoices.manage', 'sales.invoices.approve'] },
      { label: 'Receipts', to: '/sales/receipts', permissions: ['sales.view', 'sales.receipts.manage'] },
      { label: 'Receivables', to: '/sales/receivables', permissions: ['sales.view', 'sales.receipts.manage', 'reports.view'] },
      { label: 'POs & work orders', to: '/sales/orders', permissions: ['sales.view', 'sales.orders.manage', 'sales.invoices.manage'] },
    ],
  },
  {
    section: 'Expenses',
    items: [
      { label: 'Expenses', to: '/expenses', permissions: ['expenses.view', 'expenses.manage', 'expenses.approve', 'expenses.pay'] },
      { label: 'Travel requests', to: '/travel', permissions: ['expenses.view', 'expenses.manage', 'expenses.approve', 'expenses.pay'] },
      { label: 'Advances', to: '/advances', permissions: ['expenses.view', 'expenses.manage', 'expenses.approve', 'expenses.pay'] },
      { label: 'Reimbursements', to: '/reimbursements', permissions: ['expenses.view', 'expenses.manage', 'expenses.approve', 'expenses.pay'] },
      { label: 'Expense categories', to: '/masters/expense-categories', permissions: ['masters.manage'] },
    ],
  },
  {
    section: 'People',
    items: [
      { label: 'Employees', to: '/masters/employees', permissions: ['employees.view', 'employees.manage'] },
      { label: 'Project allocations', to: '/people/allocations', permissions: ['employees.view', 'employees.manage', 'projects.view'] },
      { label: 'Timesheets', to: '/people/timesheets' },
    ],
  },
  {
    section: 'Reports',
    items: [
      { label: 'Project finance', to: '/reports/projects', permissions: ['reports.view'] },
      { label: 'Vendor summary', to: '/reports/vendors', permissions: ['reports.view'] },
      { label: 'Registers', to: '/reports/registers', permissions: ['reports.view', 'sales.view', 'expenses.view'] },
      { label: 'Statements', to: '/reports/statements', permissions: ['reports.view', 'sales.view', 'expenses.view'] },
      { label: 'Tax summary', to: '/reports/tax', permissions: ['reports.view'] },
      { label: 'Travel & claims', to: '/reports/claims', permissions: ['reports.view', 'expenses.view'] },
      { label: 'Scheduled reports', to: '/reports/schedules', permissions: ['reports.view'] },
      { label: 'Project employee cost', to: '/people/cost', permissions: ['employees.view', 'employees.manage', 'reports.view'] },
      { label: 'Receivables', to: '/sales/receivables', permissions: ['sales.view', 'sales.receipts.manage', 'reports.view'] },
    ],
  },
]

export function AppShell() {
  const { user, logout } = useAuth()
  const { can } = useAccess()
  const [open, setOpen] = useState(false)

  return (
    <div className="min-h-screen lg:grid lg:grid-cols-[240px_1fr] print:block">
      <aside
        className={`print:hidden fixed inset-y-0 left-0 z-30 w-60 transform overflow-y-auto bg-brand-900 text-slate-200 transition lg:sticky lg:top-0 lg:h-screen lg:translate-x-0 ${open ? 'translate-x-0' : '-translate-x-full'}`}
      >
        <div className="flex h-14 items-center px-5 text-base font-semibold text-white">Billing Platform</div>
        <nav className="space-y-5 px-3 pb-6" aria-label="Main">
          {(user?.isPlatformAdmin ? platformNavigation : navigation).map((group) => (
            <div key={group.section}>
              <p className="px-2 pb-1.5 text-xs font-medium tracking-wide text-slate-400 uppercase">{group.section}</p>
              <ul className="space-y-0.5">
                {group.items.filter((item) => !item.permissions || can(...item.permissions)).map((item) => (
                  <li key={item.label}>
                    {item.to ? (
                      <NavLink
                        to={item.to}
                        end={item.to === '/'}
                        onClick={() => setOpen(false)}
                        className={({ isActive }) =>
                          `block rounded-md px-2 py-1.5 text-sm ${isActive ? 'bg-brand-700 text-white' : 'hover:bg-brand-800 hover:text-white'}`
                        }
                      >
                        {item.label}
                      </NavLink>
                    ) : (
                      <span className="flex items-center justify-between rounded-md px-2 py-1.5 text-sm text-slate-500" title="Coming in a later sprint">
                        {item.label}
                        <span className="text-[10px] tracking-wide uppercase">soon</span>
                      </span>
                    )}
                  </li>
                ))}
              </ul>
            </div>
          ))}
        </nav>
      </aside>
      {open && <div className="fixed inset-0 z-20 bg-slate-900/40 lg:hidden" onClick={() => setOpen(false)} />}

      <div className="flex min-w-0 flex-col">
        <header className="print:hidden sticky top-0 z-10 flex h-14 items-center justify-between gap-4 border-b border-slate-200 bg-white px-4 sm:px-6">
          <Button variant="ghost" className="lg:hidden" onClick={() => setOpen(true)} aria-label="Open navigation">☰</Button>
          <span className="truncate text-sm text-slate-500">{user?.tenantName}</span>
          <div className="flex items-center gap-3">
            <NotificationBell />
            <Link to="/account" className="hidden text-sm text-slate-700 hover:text-brand-700 hover:underline sm:inline" title="My account">{user?.displayName}</Link>
            <Button variant="secondary" onClick={logout}>Sign out</Button>
          </div>
        </header>
        <main className="mx-auto w-full max-w-6xl flex-1 p-4 sm:p-6 print:max-w-none print:p-0">
          <Outlet />
        </main>
      </div>
    </div>
  )
}
