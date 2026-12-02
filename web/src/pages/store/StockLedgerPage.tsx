import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { api } from '../../lib/api'
import type { Paged } from '../../lib/types'
import { date, money, qty } from '../../lib/format'
import { DataTable, Pager } from '../../components/DataTable'
import { Card, Field, Input, Select } from '../../components/ui'
import { movementTypes, type Movement } from './storeTypes'

type Option = { id: string; code: string; name: string }

export function StockLedgerPage() {
  const [params, setParams] = useSearchParams()
  const [page, setPage] = useState(1)
  const stores = useQuery({ queryKey: ['options', '/stores'], queryFn: () => api<Paged<Option>>('/stores?pageSize=200&status=active') })
  const materials = useQuery({ queryKey: ['options', '/materials'], queryFn: () => api<Paged<Option>>('/materials?pageSize=200&status=active') })
  const projects = useQuery({ queryKey: ['options', '/projects'], queryFn: () => api<Paged<Option>>('/projects?pageSize=200&status=active') })
  const filter = (key: string, value: string) => {
    const next = new URLSearchParams(params)
    if (value) next.set(key, value)
    else next.delete(key)
    setParams(next, { replace: true })
    setPage(1)
  }

  const query = new URLSearchParams(params)
  query.set('page', String(page))
  query.set('pageSize', '50')
  const movements = useQuery({ queryKey: ['/stock-movements', query.toString()], queryFn: () => api<Paged<Movement>>(`/stock-movements?${query}`) })
  const select = (key: string, label: string, options: Option[] | undefined) => (
    <Field label={label}>
      <Select value={params.get(key) ?? ''} onChange={(e) => filter(key, e.target.value)}>
        <option value="">All</option>
        {options?.map((o) => <option key={o.id} value={o.id}>{o.code} · {o.name}</option>)}
      </Select>
    </Field>
  )

  return (
    <div className="space-y-6">
      <h1 className="text-2xl font-semibold text-slate-900">Stock ledger</h1>
      <Card>
        <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-5">
          {select('materialId', 'Material', materials.data?.items)}
          {select('warehouseId', 'Store', stores.data?.items)}
          {select('projectId', 'Project', projects.data?.items)}
          <Field label="From"><Input type="date" value={params.get('from') ?? ''} onChange={(e) => filter('from', e.target.value)} /></Field>
          <Field label="To"><Input type="date" value={params.get('to') ?? ''} onChange={(e) => filter('to', e.target.value)} /></Field>
        </div>
      </Card>
      <Card title={movements.data ? `${movements.data.total} entries` : ''}>
        <DataTable
          rows={movements.data?.items}
          loading={movements.isLoading}
          empty="No stock movements match."
          columns={[
            { header: 'Date', cell: (m) => date(m.movementDate), className: 'whitespace-nowrap' },
            { header: 'Document', cell: (m) => <Link className="text-brand-700 hover:underline" to={`/store/documents/${m.sourceDocumentId}`}>{m.sourceDocumentNo ?? m.sourceDocumentType}</Link> },
            { header: 'Type', cell: (m) => movementTypes[m.movementType] },
            { header: 'Material', cell: (m) => m.materialCode },
            { header: 'Store', cell: (m) => m.warehouseCode, className: 'hidden md:table-cell' },
            { header: 'Batch', cell: (m) => m.batchNo ?? '–', className: 'hidden lg:table-cell' },
            { header: 'In / out', cell: (m) => <span className={m.quantity < 0 ? 'text-red-700' : 'text-green-700'}>{m.quantity > 0 ? '+' : ''}{qty(m.quantity)}</span>, className: 'text-right' },
            { header: 'Unit cost', cell: (m) => money(m.unitCost), className: 'text-right hidden md:table-cell' },
            { header: 'Value', cell: (m) => money(m.value), className: 'text-right' },
            { header: 'Balance', cell: (m) => qty(m.balanceAfter), className: 'text-right' },
          ]}
        />
        {movements.data && <Pager page={page} pageSize={movements.data.pageSize} total={movements.data.total} onPage={setPage} />}
      </Card>
    </div>
  )
}
