import { useQuery } from '@tanstack/react-query'
import { api } from '../../lib/api'
import { useList } from '../../lib/options'
import { count, date, money } from '../../lib/format'
import { useUrlFilters } from '../../components/ListFilters'
import { DataTable } from '../../components/DataTable'
import { DocumentStatus } from '../../components/DocumentStatus'
import { Card, Field, Input, Select, Tabs } from '../../components/ui'
import { invoiceStatuses, paymentModes, receiptStatuses } from '../sales/salesTypes'
import { claimStatuses } from '../claims/claimTypes'
import { ReportHeader, Totals } from './ReportHeader'

type InvoiceRow = {
  invoiceNo: string; invoiceDate: string; dueDate: string; customerCode: string; customerName: string; customerGstin: string | null; projectCode: string | null
  orderNo: string | null; taxable: number; cgst: number; sgst: number; igst: number; otherTax: number; gross: number; tds: number; net: number; received: number
  credited: number; outstanding: number; status: number
}
type ReceiptRow = { receiptNo: string; receiptDate: string; customerCode: string; customerName: string; mode: number; instrumentNo: string | null; bankName: string | null; amount: number; allocated: number; unallocated: number; status: number }
type ExpenseRow = {
  documentNo: string; documentDate: string; payeeType: number; payee: string | null; employeeName: string | null; projectCode: string | null; billNo: string | null
  description: string; taxable: number; tax: number; deductions: number; net: number; paid: number; balance: number; status: number
}

const tabs = [['invoices', 'Invoice register'], ['receipts', 'Receipt register'], ['expenses', 'Expense register']] as const
const sum = <T,>(rows: T[] | undefined, f: (r: T) => number) => money((rows ?? []).reduce((s, r) => s + f(r), 0))

/** Invoice, receipt and expense registers (PRD section 29) with Excel/CSV export. */
export function RegistersPage() {
  const filters = useUrlFilters()
  const tab = (filters.get('tab') || 'invoices') as (typeof tabs)[number][0]
  const customers = useList('/customers')
  const vendors = useList('/vendors')
  const projects = useList('/projects')
  const query = new URLSearchParams()
  for (const key of ['from', 'to', 'projectId']) if (filters.get(key)) query.set(key, filters.get(key))
  if (tab !== 'expenses' && filters.get('customerId')) query.set('customerId', filters.get('customerId'))
  if (tab === 'expenses' && filters.get('vendorId')) query.set('vendorId', filters.get('vendorId'))
  const path = `/reports/${tab === 'invoices' ? 'invoice' : tab === 'receipts' ? 'receipt' : 'expense'}-register?${query}`
  const customer = tab !== 'expenses' && customers.find((c) => c.id === filters.get('customerId'))
  const vendor = tab === 'expenses' && vendors.find((v) => v.id === filters.get('vendorId'))
  const project = projects.find((p) => p.id === filters.get('projectId'))
  const scope = [customer && `Customer: ${customer.code}, ${customer.legalName}`, vendor && `Vendor: ${vendor.code}, ${vendor.legalName}`, project && `Project: ${project.code}, ${project.name}`].filter(Boolean).join('. ')
  const rows = useQuery({ queryKey: ['register', path], queryFn: () => api<unknown[]>(path) })

  return (
    <div className="space-y-6">
      <ReportHeader title={tabs.find((t) => t[0] === tab)![1]} subtitle="Every numbered document in the period, with taxes and what is still due." path={path} fileName={`${tab}-register`} scope={scope} />
      <Tabs label="Register" items={tabs} value={tab} onChange={(k) => filters.set('tab', k === 'invoices' ? '' : k)} />
      <div className="filter-bar">
        <Field label="From"><Input type="date" value={filters.get('from')} onChange={(e) => filters.set('from', e.target.value)} /></Field>
        <Field label="To"><Input type="date" value={filters.get('to')} onChange={(e) => filters.set('to', e.target.value)} /></Field>
        {tab !== 'expenses' ? (
          <Field label="Customer">
            <Select className="w-56" value={filters.get('customerId')} onChange={(e) => filters.set('customerId', e.target.value)}>
              <option value="">All customers</option>
              {customers.map((c) => <option key={c.id} value={c.id}>{c.code} · {c.legalName}</option>)}
            </Select>
          </Field>
        ) : (
          <Field label="Vendor">
            <Select className="w-56" value={filters.get('vendorId')} onChange={(e) => filters.set('vendorId', e.target.value)}>
              <option value="">All payees</option>
              {vendors.map((v) => <option key={v.id} value={v.id}>{v.code} · {v.legalName}</option>)}
            </Select>
          </Field>
        )}
        {tab !== 'receipts' && (
          <Field label="Project">
            <Select className="w-56" value={filters.get('projectId')} onChange={(e) => filters.set('projectId', e.target.value)}>
              <option value="">All projects</option>
              {projects.map((p) => <option key={p.id} value={p.id}>{p.code} · {p.name}</option>)}
            </Select>
          </Field>
        )}
      </div>

      <Card title={rows.data ? count(rows.data.length, 'document') : 'Documents'}>
        {tab === 'invoices' && (() => {
          const data = rows.data as InvoiceRow[] | undefined
          return (
            <>
              <DataTable
                rows={data?.map((r) => ({ ...r, id: r.invoiceNo }))}
                loading={rows.isLoading} error={rows.isError}
                empty="No invoices in this period."
                columns={[
                  { header: 'Number', cell: (r) => <span className="font-medium whitespace-nowrap">{r.invoiceNo}</span> },
                  { header: 'Date', cell: (r) => date(r.invoiceDate), className: 'whitespace-nowrap' },
                  { header: 'Customer', cell: (r) => <span className="block min-w-40">{r.customerName}{r.customerGstin && <span className="block text-xs text-muted">{r.customerGstin}</span>}</span> },
                  { header: 'Taxable', cell: (r) => money(r.taxable), className: 'text-right' },
                  { header: 'GST', cell: (r) => money(r.cgst + r.sgst + r.igst), className: 'text-right hidden lg:table-cell 2xl:hidden' },
                  { header: 'CGST', cell: (r) => money(r.cgst), className: 'text-right hidden 2xl:table-cell' },
                  { header: 'SGST', cell: (r) => money(r.sgst), className: 'text-right hidden 2xl:table-cell' },
                  { header: 'IGST', cell: (r) => money(r.igst), className: 'text-right hidden 2xl:table-cell' },
                  { header: 'TDS', cell: (r) => money(r.tds), className: 'text-right hidden md:table-cell' },
                  { header: 'Net', cell: (r) => money(r.net), className: 'text-right' },
                  { header: 'Due', cell: (r) => money(r.outstanding), className: 'text-right' },
                  { header: 'Status', cell: (r) => <DocumentStatus status={r.status} labels={invoiceStatuses} /> },
                ]}
              />
              <p className="mt-4 text-xs text-muted">Totals leave out cancelled invoices.</p>
              <Totals cells={[['Taxable', sum(data, (r) => r.status === 7 ? 0 : r.taxable)], ['GST', sum(data, (r) => r.status === 7 ? 0 : r.cgst + r.sgst + r.igst + r.otherTax)],
                ['TDS', sum(data, (r) => r.status === 7 ? 0 : r.tds)], ['Net', sum(data, (r) => r.status === 7 ? 0 : r.net)], ['Credited', sum(data, (r) => r.credited)], ['Still due', sum(data, (r) => r.outstanding)]]} />
            </>
          )
        })()}
        {tab === 'receipts' && (() => {
          const data = rows.data as ReceiptRow[] | undefined
          return (
            <>
              <DataTable
                rows={data?.map((r) => ({ ...r, id: r.receiptNo }))}
                loading={rows.isLoading} error={rows.isError}
                empty="No receipts in this period."
                columns={[
                  { header: 'Number', cell: (r) => <span className="font-medium whitespace-nowrap">{r.receiptNo}</span> },
                  { header: 'Date', cell: (r) => date(r.receiptDate), className: 'whitespace-nowrap' },
                  { header: 'Customer', cell: (r) => r.customerName },
                  { header: 'Mode', cell: (r) => `${paymentModes[r.mode]}${r.instrumentNo ? ` · ${r.instrumentNo}` : ''}`, className: 'hidden md:table-cell' },
                  { header: 'Amount', cell: (r) => money(r.amount), className: 'text-right' },
                  { header: 'Allocated', cell: (r) => money(r.allocated), className: 'text-right hidden md:table-cell' },
                  { header: 'Unallocated', cell: (r) => money(r.unallocated), className: 'text-right' },
                  { header: 'Status', cell: (r) => <DocumentStatus status={r.status} labels={receiptStatuses} /> },
                ]}
              />
              <p className="mt-4 text-xs text-muted">Totals leave out cancelled receipts.</p>
              <Totals cells={[['Received', sum(data, (r) => r.status === 2 ? 0 : r.amount)], ['Unallocated', sum(data, (r) => r.unallocated)]]} />
            </>
          )
        })()}
        {tab === 'expenses' && (() => {
          const data = rows.data as ExpenseRow[] | undefined
          const live = (r: ExpenseRow) => r.status !== 8 && r.status !== 4
          return (
            <>
              <DataTable
                rows={data?.map((r) => ({ ...r, id: r.documentNo }))}
                loading={rows.isLoading} error={rows.isError}
                empty="No expenses in this period."
                columns={[
                  { header: 'Number', cell: (r) => <span className="font-medium whitespace-nowrap">{r.documentNo}</span> },
                  { header: 'Date', cell: (r) => date(r.documentDate), className: 'whitespace-nowrap' },
                  { header: 'Payee', cell: (r) => <span>{r.payee}<span className="block text-xs text-muted">{r.description}{r.billNo ? ` · bill ${r.billNo}` : ''}</span></span> },
                  { header: 'Project', cell: (r) => r.projectCode ?? '–', className: 'hidden md:table-cell' },
                  { header: 'Before tax', cell: (r) => money(r.taxable), className: 'text-right' },
                  { header: 'GST', cell: (r) => money(r.tax), className: 'text-right hidden lg:table-cell' },
                  { header: 'TDS', cell: (r) => money(r.deductions), className: 'text-right hidden lg:table-cell' },
                  { header: 'Net', cell: (r) => money(r.net), className: 'text-right' },
                  { header: 'To pay', cell: (r) => money(r.balance), className: 'text-right' },
                  { header: 'Status', cell: (r) => <DocumentStatus status={r.status} labels={claimStatuses} /> },
                ]}
              />
              <p className="mt-4 text-xs text-muted">Totals leave out rejected and cancelled expenses.</p>
              <Totals cells={[['Before tax', sum(data, (r) => live(r) ? r.taxable : 0)], ['GST', sum(data, (r) => live(r) ? r.tax : 0)], ['TDS', sum(data, (r) => live(r) ? r.deductions : 0)],
                ['Net', sum(data, (r) => live(r) ? r.net : 0)], ['Paid', sum(data, (r) => r.paid)], ['To pay', sum(data, (r) => r.balance)]]} />
            </>
          )
        })()}
      </Card>
    </div>
  )
}
