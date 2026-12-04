import { useQuery } from '@tanstack/react-query'
import { useDeferredValue, useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { api } from '../../lib/api'
import type { Paged } from '../../lib/types'
import { useAccess } from '../../lib/access'
import { date, money } from '../../lib/format'
import { DataTable, Pager } from '../../components/DataTable'
import { DocumentStatus } from '../../components/DocumentStatus'
import { Button, Card, Input } from '../../components/ui'
import { paymentModes, receiptStatuses } from './salesTypes'

type Row = { id: string; receiptNo: string; receiptDate: string; customerCode: string; customerName: string; mode: number; instrumentNo: string | null; amount: number; unallocated: number; status: number }

export function ReceiptsPage() {
  const { can } = useAccess()
  const navigate = useNavigate()
  const [page, setPage] = useState(1)
  const [search, setSearch] = useState('')
  const [unallocated, setUnallocated] = useState(false)
  const term = useDeferredValue(search)
  const rows = useQuery({
    queryKey: ['/receipts', term, page, unallocated],
    queryFn: () => api<Paged<Row>>(`/receipts?search=${encodeURIComponent(term)}&page=${page}&pageSize=25${unallocated ? '&unallocated=true' : ''}`),
  })

  return (
    <div className="space-y-6">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <h1 className="text-2xl font-semibold text-slate-900">Receipts</h1>
        {can('sales.receipts.manage') && <Button onClick={() => navigate('/sales/receipts/new')}>Record receipt</Button>}
      </div>
      <Card
        title={rows.data ? `${rows.data.total} receipts` : ''}
        actions={
          <div className="flex items-center gap-3">
            <label className="flex items-center gap-1.5 text-sm"><input type="checkbox" checked={unallocated} onChange={(e) => { setUnallocated(e.target.checked); setPage(1) }} /> With unallocated amount</label>
            <Input placeholder="Number, cheque/UTR or customer" className="w-56" value={search} onChange={(e) => { setSearch(e.target.value); setPage(1) }} />
          </div>
        }
      >
        <DataTable
          rows={rows.data?.items}
          loading={rows.isLoading}
          onRowClick={(r) => navigate(`/sales/receipts/${r.id}`)}
          empty="No receipts yet."
          columns={[
            { header: 'Number', cell: (r) => <span className="font-medium text-brand-700">{r.receiptNo}</span> },
            { header: 'Date', cell: (r) => date(r.receiptDate), className: 'whitespace-nowrap' },
            { header: 'Customer', cell: (r) => r.customerName },
            { header: 'Mode', cell: (r) => [paymentModes[r.mode], r.instrumentNo].filter(Boolean).join(' · '), className: 'hidden md:table-cell' },
            { header: 'Amount', cell: (r) => money(r.amount), className: 'text-right' },
            { header: 'Unallocated', cell: (r) => (r.unallocated ? money(r.unallocated) : '–'), className: 'text-right hidden md:table-cell' },
            { header: 'Status', cell: (r) => <DocumentStatus status={r.status} labels={receiptStatuses} /> },
          ]}
        />
        {rows.data && <Pager page={page} pageSize={rows.data.pageSize} total={rows.data.total} onPage={setPage} />}
      </Card>
    </div>
  )
}
