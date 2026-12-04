import { useQuery } from '@tanstack/react-query'
import { useDeferredValue, useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { api } from '../../lib/api'
import type { Paged } from '../../lib/types'
import { date, money } from '../../lib/format'
import { DataTable, Pager } from '../../components/DataTable'
import { DocumentStatus } from '../../components/DocumentStatus'
import { Card, Input, Select } from '../../components/ui'
import { creditNoteStatuses } from './salesTypes'

type Row = {
  id: string; creditNoteNo: string | null; creditNoteDate: string; customerCode: string; customerName: string; invoiceNo: string | null; reason: string
  taxableTotal: number; netTotal: number; status: number
}

export function CreditNotesPage() {
  const navigate = useNavigate()
  const [page, setPage] = useState(1)
  const [search, setSearch] = useState('')
  const [status, setStatus] = useState('')
  const term = useDeferredValue(search)
  const query = new URLSearchParams({ search: term, page: String(page), pageSize: '25' })
  if (status) query.set('status', status)
  const rows = useQuery({ queryKey: ['/credit-notes', query.toString()], queryFn: () => api<Paged<Row>>(`/credit-notes?${query}`) })

  return (
    <div className="space-y-6">
      <div>
        <h1 className="text-2xl font-semibold text-slate-900">Credit notes</h1>
        <p className="mt-1 text-sm text-slate-500">Raise a credit note from a posted invoice: open the invoice and choose Credit note.</p>
      </div>
      <Card
        title={rows.data ? `${rows.data.total} credit notes` : ''}
        actions={
          <div className="flex flex-wrap justify-end gap-2">
            <Select aria-label="Status" className="w-36" value={status} onChange={(e) => { setStatus(e.target.value); setPage(1) }}>
              <option value="">All statuses</option>
              {Object.entries(creditNoteStatuses).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}
            </Select>
            <Input placeholder="Number, invoice or customer" className="w-52" value={search} onChange={(e) => { setSearch(e.target.value); setPage(1) }} />
          </div>
        }
      >
        <DataTable
          rows={rows.data?.items}
          loading={rows.isLoading}
          onRowClick={(r) => navigate(`/sales/credit-notes/${r.id}`)}
          empty="No credit notes yet."
          columns={[
            { header: 'Number', cell: (r) => <span className="font-medium text-brand-700">{r.creditNoteNo ?? 'Draft'}</span> },
            { header: 'Date', cell: (r) => date(r.creditNoteDate), className: 'whitespace-nowrap' },
            { header: 'Customer', cell: (r) => r.customerName },
            { header: 'Invoice', cell: (r) => r.invoiceNo ?? '–', className: 'whitespace-nowrap' },
            { header: 'Reason', cell: (r) => r.reason, className: 'hidden lg:table-cell' },
            { header: 'Taxable', cell: (r) => money(r.taxableTotal), className: 'text-right hidden md:table-cell' },
            { header: 'Net', cell: (r) => money(r.netTotal), className: 'text-right' },
            { header: 'Status', cell: (r) => <DocumentStatus status={r.status} labels={creditNoteStatuses} /> },
          ]}
        />
        {rows.data && <Pager page={page} pageSize={rows.data.pageSize} total={rows.data.total} onPage={setPage} />}
      </Card>
    </div>
  )
}
