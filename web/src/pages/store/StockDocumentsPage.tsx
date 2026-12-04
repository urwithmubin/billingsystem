import { useQuery } from '@tanstack/react-query'
import { useDeferredValue, useState } from 'react'
import { useNavigate, useSearchParams } from 'react-router-dom'
import { api } from '../../lib/api'
import type { Paged } from '../../lib/types'
import { useAccess } from '../../lib/access'
import { date } from '../../lib/format'
import { DataTable, Pager } from '../../components/DataTable'
import { DocumentStatus, documentStatuses } from '../../components/DocumentStatus'
import { Button, Card, Input, Select } from '../../components/ui'
import { ImportDialog } from '../../components/ImportDialog'
import { documentTypes, typeLabel, type StockDocumentSummary } from './storeTypes'

export function StockDocumentsPage() {
  const { can } = useAccess()
  const navigate = useNavigate()
  const [params, setParams] = useSearchParams()
  const [search, setSearch] = useState('')
  const [page, setPage] = useState(1)
  const [importing, setImporting] = useState(false)
  const term = useDeferredValue(search)
  const type = params.get('type') ?? ''
  const status = params.get('status') ?? ''
  const filter = (key: string, value: string) => {
    const next = new URLSearchParams(params)
    if (value) next.set(key, value)
    else next.delete(key)
    setParams(next, { replace: true })
    setPage(1)
  }

  const query = new URLSearchParams({ search: term, page: String(page), pageSize: '25' })
  if (type) query.set('type', type)
  if (status) query.set('status', status)
  const rows = useQuery({ queryKey: ['/stock-documents', query.toString()], queryFn: () => api<Paged<StockDocumentSummary>>(`/stock-documents?${query}`) })

  return (
    <div className="space-y-6">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <h1 className="text-2xl font-semibold text-slate-900">Store transactions</h1>
        {can('store.manage') && (
          <div className="flex gap-2">
            <Button variant="secondary" onClick={() => setImporting(true)}>Import opening stock</Button>
            <Select aria-label="New transaction" className="w-auto" value="" onChange={(e) => e.target.value && navigate(`/store/documents/new?type=${e.target.value}`)}>
              <option value="">New transaction…</option>
              {documentTypes.map((t) => <option key={t.value} value={t.value}>{t.label}</option>)}
            </Select>
          </div>
        )}
      </div>
      <Card
        title={rows.data ? `${rows.data.total} transactions` : ''}
        actions={
          <div className="flex flex-wrap gap-2">
            <Select aria-label="Type" className="w-40" value={type} onChange={(e) => filter('type', e.target.value)}>
              <option value="">All types</option>
              {documentTypes.map((t) => <option key={t.value} value={t.key}>{t.short}</option>)}
            </Select>
            <Select aria-label="Status" className="w-36" value={status} onChange={(e) => filter('status', e.target.value)}>
              <option value="">All statuses</option>
              {Object.entries(documentStatuses).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}
            </Select>
            <Input placeholder="Number or reference" value={search} onChange={(e) => { setSearch(e.target.value); setPage(1) }} className="w-48" />
          </div>
        }
      >
        <DataTable
          rows={rows.data?.items}
          loading={rows.isLoading}
          onRowClick={(r) => navigate(`/store/documents/${r.id}`)}
          empty="No store transactions yet."
          columns={[
            { header: 'Number', cell: (r) => <span className="font-medium text-brand-700">{r.documentNo ?? 'Draft'}</span> },
            { header: 'Date', cell: (r) => date(r.documentDate), className: 'whitespace-nowrap' },
            { header: 'Type', cell: (r) => typeLabel(r.documentType) },
            { header: 'Store', cell: (r) => (r.toWarehouseCode ? `${r.warehouseCode} → ${r.toWarehouseCode}` : r.warehouseCode) },
            { header: 'Project / vendor', cell: (r) => r.projectCode ?? r.vendorCode ?? '–', className: 'hidden md:table-cell' },
            { header: 'Lines', cell: (r) => r.lineCount, className: 'hidden md:table-cell text-right' },
            { header: 'Status', cell: (r) => <DocumentStatus status={r.status} /> },
          ]}
        />
        {rows.data && <Pager page={page} pageSize={rows.data.pageSize} total={rows.data.total} onPage={setPage} />}
      </Card>
      {importing && <ImportDialog path="/stock-documents" endpoint="/stock-documents/opening-import" title="Opening stock"
        help="Fill one row per material, store, location and batch. Each store and date becomes one draft opening document; nothing reaches stock until you post it."
        onClose={() => setImporting(false)} />}
    </div>
  )
}
