import type { IconName } from './Icon'

/**
 * Main menu, laid out as an icon rail: home first, then catalogue, stock, sales (from the quote to the payment), money out,
 * project time, approvals, reports, the books, the accountant's tools and settings.
 * `feature` is the subscription module an item belongs to; items outside the tenant's plan are hidden.
 * `adminOnly` items are for tenant admins, whatever the permissions of others.
 * `create` adds a quick "+" button on hover that opens the new-record form; the same entries feed the header's "+" menu.
 * `also` lists other pages that should light this entry up (the report pages under the Reports Center).
 */
export type NavItem = { label: string; to: string; permissions?: string[]; adminOnly?: boolean; feature?: string; create?: { to: string; permissions: string[]; label?: string }; also?: string[] }
/** `link` groups are a single top-level entry rather than a section with a submenu. `short` is the label under the rail icon. */
export type NavGroup = { key: string; label: string; short?: string; icon: IconName; items: NavItem[]; link?: boolean }

const masters = ['masters.view', 'masters.manage']
const store = ['store.view', 'store.manage']
const claims = ['expenses.view', 'expenses.manage', 'expenses.approve', 'expenses.pay']
const projects = ['projects.view', 'projects.manage']
const sales = ['sales.view', 'sales.invoices.manage', 'sales.invoices.approve']
const books = ['finance.view']
const selling = ['sales.view', 'sales.orders.manage', 'sales.invoices.manage']
const seller = ['sales.orders.manage', 'sales.invoices.manage']

export const platformNavigation: NavGroup[] = [
  { key: 'tenants', link: true, label: 'Tenants', icon: 'building', items: [{ label: 'Tenants', to: '/' }] },
  { key: 'plans', link: true, label: 'Plans', icon: 'card', items: [{ label: 'Plans', to: '/platform/plans' }] },
]

/** Report pages reached from the Reports Center; they keep the Reports entry lit. */
export const reportPaths = ['/reports', '/people/cost']

export const navigation: NavGroup[] = [
  { key: 'home', link: true, label: 'Home', icon: 'home', items: [{ label: 'Dashboard', to: '/' }] },
  {
    key: 'catalog',
    label: 'Product catalog',
    short: 'Product Catalog',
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
      { label: 'Quotes', to: '/sales/quotes', permissions: selling, feature: 'sales', create: { to: '/sales/quotes/new', permissions: seller, label: 'Quote' } },
      { label: 'Sales orders', to: '/sales/orders', permissions: selling, feature: 'sales', create: { to: '/sales/orders/new', permissions: ['sales.orders.manage'], label: 'Sales order' } },
      { label: 'Invoices', to: '/sales/invoices', permissions: sales, feature: 'sales', create: { to: '/sales/invoices/new', permissions: ['sales.invoices.manage'], label: 'Invoice' } },
      { label: 'Delivery challans', to: '/sales/challans', permissions: selling, feature: 'sales', create: { to: '/sales/challans/new', permissions: seller, label: 'Delivery challan' } },
      { label: 'Payments received', to: '/sales/receipts', permissions: ['sales.view', 'sales.receipts.manage'], feature: 'sales', create: { to: '/sales/receipts/new', permissions: ['sales.receipts.manage'], label: 'Payment received' } },
      { label: 'Credit notes', to: '/sales/credit-notes', permissions: sales, feature: 'sales' },
      { label: 'E-way bills', to: '/sales/eway-bills', permissions: selling, feature: 'sales' },
      { label: 'Recurring invoices', to: '/sales/recurring', permissions: ['sales.invoices.manage'], feature: 'sales' },
      { label: 'Receivables', to: '/sales/receivables', permissions: ['sales.view', 'sales.receipts.manage', 'reports.view'], feature: 'sales' },
    ],
  },
  {
    key: 'expenses',
    label: 'Expenses',
    icon: 'receipt',
    items: [
      { label: 'Vendors', to: '/masters/vendors', permissions: masters },
      { label: 'Expenses', to: '/expenses', permissions: claims, feature: 'expenses', create: { to: '/expenses/new', permissions: ['expenses.manage'], label: 'Expense' } },
      { label: 'Travel requests', to: '/travel', permissions: claims, feature: 'expenses', create: { to: '/travel/new', permissions: ['expenses.manage'], label: 'Travel request' } },
      { label: 'Advances', to: '/advances', permissions: claims, feature: 'expenses', create: { to: '/advances/new', permissions: ['expenses.manage'], label: 'Advance' } },
      { label: 'Reimbursements', to: '/reimbursements', permissions: claims, feature: 'expenses' },
      { label: 'Expense categories', to: '/masters/expense-categories', permissions: ['masters.manage'], feature: 'expenses' },
    ],
  },
  {
    key: 'time',
    label: 'Time tracking',
    short: 'Time Tracking',
    icon: 'clock',
    items: [
      { label: 'Projects', to: '/masters/projects', permissions: projects },
      { label: 'Timesheets', to: '/people/timesheets', feature: 'people' },
      { label: 'Project allocations', to: '/people/allocations', permissions: ['employees.view', 'employees.manage', 'projects.view'], feature: 'people' },
      { label: 'Employees', to: '/masters/employees', permissions: ['employees.view', 'employees.manage'], feature: 'people' },
      { label: 'Cost centers', to: '/masters/cost-centers', permissions: projects },
    ],
  },
  { key: 'approvals', link: true, label: 'Approvals', icon: 'check', items: [{ label: 'My approvals', to: '/approvals' }] },
  {
    key: 'reports',
    link: true,
    label: 'Reports',
    icon: 'chart',
    items: [{ label: 'Reports Center', to: '/reports', permissions: ['reports.view', 'sales.view', 'expenses.view', 'employees.view'], feature: 'reports', also: reportPaths }],
  },
  {
    key: 'finance',
    label: 'Finance',
    icon: 'bank',
    items: [
      { label: 'Day book', to: '/finance/day-book', permissions: books, feature: 'reports' },
      { label: 'Vouchers', to: '/finance/vouchers', permissions: ['finance.view', 'finance.vouchers.manage'], feature: 'reports', create: { to: '/finance/vouchers/new', permissions: ['finance.vouchers.manage'], label: 'Voucher' } },
      { label: 'Ledgers', to: '/finance/ledgers', permissions: books, feature: 'reports' },
      { label: 'Statement of account', to: '/reports/statements', permissions: ['reports.view'], feature: 'reports' },
      { label: 'Trial balance', to: '/finance/trial-balance', permissions: books, feature: 'reports' },
      { label: 'Profit and loss', to: '/finance/profit-loss', permissions: books, feature: 'reports' },
      { label: 'Balance sheet', to: '/finance/balance-sheet', permissions: books, feature: 'reports' },
      { label: 'Cash flow', to: '/finance/cash-flow', permissions: books, feature: 'reports' },
      { label: 'Bank reconciliation', to: '/finance/reconciliation', permissions: ['finance.view', 'finance.vouchers.manage'], feature: 'reports' },
      { label: 'Year end', to: '/finance/years', permissions: ['finance.view', 'finance.accounts.manage'], feature: 'reports' },
    ],
  },
  {
    key: 'accountant',
    label: 'Accountant',
    short: 'Accounts',
    icon: 'ledger',
    items: [
      { label: 'Chart of accounts', to: '/finance/accounts', permissions: ['finance.view', 'finance.accounts.manage'], feature: 'reports' },
      { label: 'Posting rules', to: '/finance/posting-rules', permissions: ['finance.view', 'finance.accounts.manage'], feature: 'reports' },
      { label: 'Ledger mapping', to: '/accounting/mappings', permissions: ['accounting.export'], feature: 'reports' },
      { label: 'Voucher export', to: '/accounting/exports', permissions: ['accounting.export'], feature: 'reports' },
      { label: 'Tax categories', to: '/masters/tax-categories', permissions: masters },
      { label: 'Tax additions', to: '/masters/tax-additions', permissions: masters },
      { label: 'Tax deductions', to: '/masters/tax-deductions', permissions: masters },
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
      { label: 'E-mail & WhatsApp', to: '/setup/messaging', adminOnly: true },
      { label: 'Audit trail', to: '/setup/audit', permissions: ['audit.view'] },
      { label: 'Message log', to: '/setup/emails', permissions: ['audit.view'] },
    ],
  },
]

/** True when `pathname` is `to` or a page below it, so detail pages keep their menu entry lit. */
export function matches(to: string, pathname: string) {
  if (to === '/') return pathname === '/'
  return pathname === to || pathname.startsWith(`${to}/`)
}

/** How closely an item matches the page: the longest matching path wins, so a parent page is not lit while a sibling is open. */
export function matchLength(item: NavItem, pathname: string) {
  return Math.max(-1, ...[item.to, ...(item.also ?? [])].filter((p) => matches(p, pathname)).map((p) => p.length))
}

