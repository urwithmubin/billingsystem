import { useQuery } from '@tanstack/react-query'
import { useDeferredValue, useState } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { api } from '../../lib/api'
import type { Paged } from '../../lib/types'
import { useAccess } from '../../lib/access'
import { date, money } from '../../lib/format'
import { useList } from '../../lib/options'
import { DataTable, Pager } from '../../components/DataTable'
import { DocumentStatus } from '../../components/DocumentStatus'
import { useUrlFilters } from '../../components/ListFilters'
import { Button, Card, Input, Select } from '../../components/ui'
import { invoiceStatuses } from './salesTypes'

type Row = {
  id: string; invoiceNo: string | null; invoiceDate: string; dueDate: string; customerCode: string; customerName: string; projectCode: string | null
  customerOrderNo: string | null; taxableTotal: number; grossTotal: number; netTotal: number; outstanding: number; status: number
}

export function InvoicesPage() {
  const { can } = useAccess()
  const navigate = useNavigate()
  const [page, setPage] = useState(1)
  const [search, setSearch] = useState('')
  const term = useDeferredValue(search)
  const filters = useUrlFilters(() => setPage(1))
  const customers = useList('/customers')
  const query = new URLSearchParams({ search: term, page: String(page), pageSize: '25' })
  for (const key of ['status', 'customerId', 'overdue', 'from', 'to']) if (filters.get(key)) query.set(key, filters.get(key))
  const rows = useQuery({ queryKey: ['/invoices', query.toString()], queryFn: () => api<Paged<Row>>(`/invoices?${query}`) })
  const totals = rows.data?.items.reduce((t, r) => ({ net: t.net + r.netTotal, due: t.due + (r.status === 7 ? 0 : r.outstanding) }), { net: 0, due: 0 })

  return (
    <div className="space-y-6">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <h1 className="text-2xl font-semibold text-slate-900">Invoices</h1>
        <div className="flex gap-2">
          <Link to="/sales/receivables" className="self-center text-sm font-medium text-brand-700 hover:underline">Receivables →</Link>
          {can('sales.invoices.manage') && <Button onClick={() => navigate('/sales/invoices/new')}>New invoice</Button>}
        </div>
      </div>
      <Card
        title={rows.data ? `${rows.data.total} invoices${totals ? ` · this page ₹${money(totals.net)} billed, ₹${money(totals.due)} due` : ''}` : ''}
        actions={
          <div className="flex flex-wrap justify-end gap-2">
            <Select aria-label="Customer" className="w-44" value={filters.get('customerId')} onChange={(e) => filters.set('customerId', e.target.value)}>
              <option value="">All customers</option>
              {customers.map((c) => <option key={c.id} value={c.id}>{c.code} · {c.legalName}</option>)}
            </Select>
            <Select aria-label="Status" className="w-40" value={filters.get('status')} onChange={(e) => filters.set('status', e.target.value)}>
              <option value="">All statuses</option>
              {Object.entries(invoiceStatuses).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}
            </Select>
            <label className="flex items-center gap-1.5 text-sm"><input type="checkbox" checked={filters.get('overdue') === 'true'} onChange={(e) => filters.set('overdue', e.target.checked ? 'true' : '')} /> Overdue</label>
            <Input placeholder="Number or customer" className="w-44" value={search} onChange={(e) => { setSearch(e.target.value); setPage(1) }} />
          </div>
        }
      >
        <DataTable
          rows={rows.data?.items}
          loading={rows.isLoading}
          onRowClick={(r) => navigate(`/sales/invoices/${r.id}`)}
          empty="No invoices yet."
          columns={[
            { header: 'Number', cell: (r) => <span className="font-medium text-brand-700">{r.invoiceNo ?? 'Draft'}</span> },
            { header: 'Date', cell: (r) => date(r.invoiceDate), className: 'whitespace-nowrap' },
            { header: 'Customer', cell: (r) => r.customerName },
            { header: 'PO / project', cell: (r) => [r.customerOrderNo, r.projectCode].filter(Boolean).join(' · ') || '–', className: 'hidden lg:table-cell' },
            { header: 'Net', cell: (r) => money(r.netTotal), className: 'text-right' },
            { header: 'Due', cell: (r) => (r.status >= 4 && r.status <= 6 ? money(r.outstanding) : '–'), className: 'text-right hidden md:table-cell' },
            { header: 'Due date', cell: (r) => date(r.dueDate), className: 'whitespace-nowrap hidden md:table-cell' },
            { header: 'Status', cell: (r) => <DocumentStatus status={r.status} labels={invoiceStatuses} /> },
          ]}
        />
        {rows.data && <Pager page={page} pageSize={rows.data.pageSize} total={rows.data.total} onPage={setPage} />}
      </Card>
    </div>
  )
}
