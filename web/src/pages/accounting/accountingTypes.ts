export type VoucherLine = { type: string; key: string; name: string; ledger: string | null; debit: number; credit: number }
export type Voucher = {
  sourceType: string; sourceId: string; documentNo: string; date: string; voucherType: string; party: string; costCentre: string | null; narration: string
  lines: VoucherLine[]; debit: number; credit: number; balanced: boolean; mapped: boolean; entryId: string | null; exportNo: string | null; externalReference: string | null
}
export type AccountingExport = {
  id: string; exportNo: string; from: string; to: string; documents: number; totalDebit: number; createdByName: string; createdAt: string; referenced: number
}
export type Entry = {
  id: string; exportId: string; exportNo: string; sourceType: string; sourceId: string; documentNo: string; date: string; amount: number
  externalReference: string | null; referencedAt: string | null
}
export type MappingRow = { key: string; code: string; name: string; ledger: string | null }
export type MappingSummary = { type: string; total: number; mapped: number }

export const mappingTypes: Record<string, { label: string; hint: string }> = {
  customer: { label: 'Customers', hint: 'Debtor ledgers for invoices, credit notes and receipts.' },
  vendor: { label: 'Vendors', hint: 'Creditor ledgers for vendor bills and payments.' },
  employee: { label: 'Employees', hint: 'Employee ledgers for their expenses, advances and reimbursements.' },
  tax: { label: 'Taxes', hint: 'Output and input GST, and TDS deducted by customers or from vendors.' },
  'expense-category': { label: 'Expense categories', hint: 'Expense ledgers that vendor bills and claims are booked to.' },
  'payment-mode': { label: 'Bank & cash', hint: 'Where money comes in and goes out, by payment mode.' },
  project: { label: 'Projects', hint: 'Cost centres. Unmapped projects use their code.' },
  general: { label: 'General', hint: 'Sales and the rounding-off ledger.' },
  account: { label: 'Accounts', hint: 'Accounts used by vouchers entered by hand.' },
}

/** Ledger types that must be mapped before an export. Projects fall back to their code. */
export const requiredTypes = Object.keys(mappingTypes).filter((t) => t !== 'project')

export const sourceLinks: Record<string, (id: string) => string> = {
  invoice: (id) => `/sales/invoices/${id}`,
  'credit-note': (id) => `/sales/credit-notes/${id}`,
  receipt: (id) => `/sales/receipts/${id}`,
  'vendor-payment': (id) => `/expenses/${id}`,
  expense: (id) => `/expenses/${id}`,
  reimbursement: (id) => `/reimbursements/${id}`,
  advance: (id) => `/advances/${id}`,
  'advance-refund': (id) => `/advances/${id}`,
  stock: (id) => `/store/documents/${id}`,
  'stock-reversal': (id) => `/store/documents/${id}`,
  voucher: (id) => `/finance/vouchers/${id}`,
}
