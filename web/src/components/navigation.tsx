import type { ReactNode } from 'react'

/**
 * Main menu, ordered the way an accounting app is usually walked: home, catalogue, stock, money in, money out,
 * project work, the accountant's tools, reports, and settings last.
 * `feature` is the subscription module an item belongs to; items outside the tenant's plan are hidden.
 * `create` adds a quick "+" button on hover that opens the new-record form.
 */
export type NavItem = { label: string; to: string; permissions?: string[]; feature?: string; create?: { to: string; permissions: string[] } }
/** `link` groups are a single top-level entry rather than an expandable section. */
export type NavGroup = { key: string; label: string; icon: IconName; items: NavItem[]; link?: boolean }

const masters = ['masters.view', 'masters.manage']
const store = ['store.view', 'store.manage']
const claims = ['expenses.view', 'expenses.manage', 'expenses.approve', 'expenses.pay']
const projects = ['projects.view', 'projects.manage']

export const platformNavigation: NavGroup[] = [
  { key: 'tenants', link: true, label: 'Tenants', icon: 'building', items: [{ label: 'Tenants', to: '/' }] },
  { key: 'plans', link: true, label: 'Plans', icon: 'card', items: [{ label: 'Plans', to: '/platform/plans' }] },
]

export const navigation: NavGroup[] = [
  { key: 'home', link: true, label: 'Home', icon: 'home', items: [{ label: 'Dashboard', to: '/' }] },
  { key: 'approvals', link: true, label: 'My approvals', icon: 'check', items: [{ label: 'My approvals', to: '/approvals' }] },
  {
    key: 'items',
    label: 'Items',
    icon: 'tag',
    items: [
      { label: 'Materials', to: '/masters/materials', permissions: masters },
      { label: 'Services', to: '/masters/services', permissions: masters },
      { label: 'Brands', to: '/masters/brands', permissions: masters },
      { label: 'Material types', to: '/masters/material-types', permissions: masters },
      { label: 'Material subtypes', to: '/masters/material-subtypes', permissions: masters },
      { label: 'Service categories', to: '/masters/service-categories', permissions: masters },
      { label: 'Service subcategories', to: '/masters/service-subcategories', permissions: masters },
      { label: 'Units of measure', to: '/masters/uoms', permissions: masters },
    ],
  },
  {
    key: 'inventory',
    label: 'Inventory',
    icon: 'box',
    items: [
      { label: 'Stock on hand', to: '/store/stock', permissions: store, feature: 'store' },
      { label: 'Stock transactions', to: '/store/documents', permissions: store, feature: 'store' },
      { label: 'Stock ledger', to: '/store/ledger', permissions: store, feature: 'store' },
      { label: 'Stores', to: '/masters/stores', permissions: store, feature: 'store' },
    ],
  },
  {
    key: 'sales',
    label: 'Sales',
    icon: 'cart',
    items: [
      { label: 'Customers', to: '/masters/customers', permissions: masters },
      { label: 'POs & work orders', to: '/sales/orders', permissions: ['sales.view', 'sales.orders.manage', 'sales.invoices.manage'], feature: 'sales' },
      { label: 'Invoices', to: '/sales/invoices', permissions: ['sales.view', 'sales.invoices.manage', 'sales.invoices.approve'], feature: 'sales', create: { to: '/sales/invoices/new', permissions: ['sales.invoices.manage'] } },
      { label: 'Recurring invoices', to: '/sales/recurring', permissions: ['sales.invoices.manage'], feature: 'sales' },
      { label: 'Receipts', to: '/sales/receipts', permissions: ['sales.view', 'sales.receipts.manage'], feature: 'sales', create: { to: '/sales/receipts/new', permissions: ['sales.receipts.manage'] } },
      { label: 'Credit notes', to: '/sales/credit-notes', permissions: ['sales.view', 'sales.invoices.manage', 'sales.invoices.approve'], feature: 'sales' },
      { label: 'Receivables', to: '/sales/receivables', permissions: ['sales.view', 'sales.receipts.manage', 'reports.view'], feature: 'sales' },
    ],
  },
  {
    key: 'purchases',
    label: 'Purchases',
    icon: 'bag',
    items: [
      { label: 'Vendors', to: '/masters/vendors', permissions: masters },
      { label: 'Expenses', to: '/expenses', permissions: claims, feature: 'expenses', create: { to: '/expenses/new', permissions: ['expenses.manage'] } },
      { label: 'Travel requests', to: '/travel', permissions: claims, feature: 'expenses', create: { to: '/travel/new', permissions: ['expenses.manage'] } },
      { label: 'Advances', to: '/advances', permissions: claims, feature: 'expenses', create: { to: '/advances/new', permissions: ['expenses.manage'] } },
      { label: 'Reimbursements', to: '/reimbursements', permissions: claims, feature: 'expenses' },
      { label: 'Expense categories', to: '/masters/expense-categories', permissions: ['masters.manage'], feature: 'expenses' },
    ],
  },
  {
    key: 'projects',
    label: 'Projects & time',
    icon: 'clock',
    items: [
      { label: 'Projects', to: '/masters/projects', permissions: projects },
      { label: 'Cost centers', to: '/masters/cost-centers', permissions: projects },
      { label: 'Employees', to: '/masters/employees', permissions: ['employees.view', 'employees.manage'], feature: 'people' },
      { label: 'Project allocations', to: '/people/allocations', permissions: ['employees.view', 'employees.manage', 'projects.view'], feature: 'people' },
      { label: 'Timesheets', to: '/people/timesheets', feature: 'people' },
    ],
  },
  {
    key: 'accountant',
    label: 'Accountant',
    icon: 'ledger',
    items: [
      { label: 'Ledger mapping', to: '/accounting/mappings', permissions: ['accounting.export'], feature: 'reports' },
      { label: 'Voucher export', to: '/accounting/exports', permissions: ['accounting.export'], feature: 'reports' },
      { label: 'Tax categories', to: '/masters/tax-categories', permissions: masters },
      { label: 'Tax additions', to: '/masters/tax-additions', permissions: masters },
      { label: 'Tax deductions', to: '/masters/tax-deductions', permissions: masters },
    ],
  },
  {
    key: 'reports',
    label: 'Reports',
    icon: 'chart',
    items: [
      { label: 'Project finance', to: '/reports/projects', permissions: ['reports.view'], feature: 'reports' },
      { label: 'Project employee cost', to: '/people/cost', permissions: ['employees.view', 'employees.manage', 'reports.view'], feature: 'reports' },
      { label: 'Vendor summary', to: '/reports/vendors', permissions: ['reports.view'], feature: 'reports' },
      { label: 'Registers', to: '/reports/registers', permissions: ['reports.view', 'sales.view', 'expenses.view'], feature: 'reports' },
      { label: 'Statements', to: '/reports/statements', permissions: ['reports.view', 'sales.view', 'expenses.view'], feature: 'reports' },
      { label: 'Tax summary', to: '/reports/tax', permissions: ['reports.view'], feature: 'reports' },
      { label: 'Travel & claims', to: '/reports/claims', permissions: ['reports.view', 'expenses.view'], feature: 'reports' },
      { label: 'Scheduled reports', to: '/reports/schedules', permissions: ['reports.view'], feature: 'reports' },
    ],
  },
  {
    key: 'settings',
    label: 'Settings',
    icon: 'gear',
    items: [
      { label: 'Companies & branches', to: '/companies', permissions: ['setup.companies.view', 'setup.companies.manage'] },
      { label: 'Users', to: '/setup/users', permissions: ['setup.users.view', 'setup.users.manage'] },
      { label: 'Roles', to: '/setup/roles', permissions: ['setup.users.view', 'setup.users.manage'] },
      { label: 'Numbering', to: '/setup/numbering', permissions: ['setup.numbering.manage'] },
      { label: 'Approval levels', to: '/setup/approvals', permissions: ['setup.workflow.manage'] },
      { label: 'Subscription & usage', to: '/setup/subscription', permissions: ['setup.users.manage'] },
      { label: 'Audit trail', to: '/setup/audit', permissions: ['audit.view'] },
      { label: 'E-mail log', to: '/setup/emails', permissions: ['audit.view'] },
    ],
  },
]

/** True when `pathname` is `to` or a page below it, so detail pages keep their menu entry lit. */
export function matches(to: string, pathname: string) {
  if (to === '/') return pathname === '/'
  return pathname === to || pathname.startsWith(`${to}/`)
}

export type IconName = 'home' | 'check' | 'tag' | 'box' | 'cart' | 'bag' | 'clock' | 'ledger' | 'chart' | 'gear' | 'building' | 'card' | 'chevron' | 'plus' | 'collapse'

const paths: Record<IconName, ReactNode> = {
  home: <><path d="M3 10.5 12 3l9 7.5" /><path d="M5 9.5V21h14V9.5" /><path d="M10 21v-6h4v6" /></>,
  check: <><circle cx="12" cy="12" r="9" /><path d="m8 12.5 2.5 2.5L16 9.5" /></>,
  tag: <><path d="M3 12V3h9l9 9-9 9z" /><circle cx="7.5" cy="7.5" r="1.5" /></>,
  box: <><path d="M3 7.5 12 3l9 4.5v9L12 21l-9-4.5z" /><path d="M3 7.5 12 12l9-4.5M12 12v9" /></>,
  cart: <><circle cx="9" cy="20" r="1.5" /><circle cx="18" cy="20" r="1.5" /><path d="M2 3h3l2.5 12.5h12L22 7H6" /></>,
  bag: <><path d="M5 7h14l-1 14H6z" /><path d="M9 7V5a3 3 0 0 1 6 0v2" /></>,
  clock: <><circle cx="12" cy="12" r="9" /><path d="M12 7v5l3 2" /></>,
  ledger: <><path d="M4 4h12a4 4 0 0 1 4 4v12H8a4 4 0 0 1-4-4z" /><path d="M8 9h8M8 13h8M8 17h5" /></>,
  chart: <><path d="M4 20V4" /><path d="M4 20h16" /><path d="M8 16v-4M12 16V8M16 16v-6" /></>,
  gear: <><circle cx="12" cy="12" r="3" /><path d="M12 2v3M12 19v3M4.9 4.9 7 7M17 17l2.1 2.1M2 12h3M19 12h3M4.9 19.1 7 17M17 7l2.1-2.1" /></>,
  building: <><path d="M4 21V3h11v18M15 9h5v12" /><path d="M8 7h3M8 11h3M8 15h3M2 21h20" /></>,
  card: <><rect x="2" y="5" width="20" height="14" rx="2" /><path d="M2 10h20M6 15h4" /></>,
  chevron: <path d="m9 6 6 6-6 6" />,
  plus: <path d="M12 5v14M5 12h14" />,
  collapse: <><path d="m11 17-5-5 5-5" /><path d="m18 17-5-5 5-5" /></>,
}

export function Icon({ name, className = 'size-[18px]' }: { name: IconName; className?: string }) {
  return (
    <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth={1.75} strokeLinecap="round" strokeLinejoin="round" className={className} aria-hidden="true">
      {paths[name]}
    </svg>
  )
}
