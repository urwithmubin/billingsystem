import { useQuery } from '@tanstack/react-query'
import { useDeferredValue, useState } from 'react'
import { Link } from 'react-router-dom'
import { api } from '../../lib/api'
import type { Paged } from '../../lib/types'
import { money, qty } from '../../lib/format'
import { DataTable, Pager } from '../../components/DataTable'
import { Card, Input, Select } from '../../components/ui'

type Balance = {
  materialId: string; materialCode: string; materialName: string; baseUomCode: string; warehouseId: string; warehouseCode: string
  locationId: string | null; batchNo: string | null; quantity: number; averageCost: number; value: number
}
type LowStock = { materialId: string; materialCode: string; materialName: string; baseUomCode: string; reorderLevel: number; quantity: number; shortfall: number }
type Store = { id: string; code: string; name: string; locations: { id: string; code: string }[] }

export function StockPage() {
  const [store, setStore] = useState('')
  const [search, setSearch] = useState('')
  const [page, setPage] = useState(1)
  const term = useDeferredValue(search)
  const stores = useQuery({ queryKey: ['options', '/stores'], queryFn: () => api<Paged<Store>>('/stores?pageSize=200&status=active') })
  const query = new URLSearchParams({ search: term, page: String(page), pageSize: '50' })
  if (store) query.set('warehouseId', store)
  const balances = useQuery({ queryKey: ['/stock-balances', query.toString()], queryFn: () => api<Paged<Balance>>(`/stock-balances?${query}`) })
  const low = useQuery({ queryKey: ['/stock-balances', 'low', store], queryFn: () => api<LowStock[]>(`/stock-balances/low-stock${store ? `?warehouseId=${store}` : ''}`) })
  const locationCode = (b: Balance) => stores.data?.items.find((s) => s.id === b.warehouseId)?.locations.find((l) => l.id === b.locationId)?.code
  const total = balances.data?.items.reduce((sum, b) => sum + b.value, 0) ?? 0

  return (
    <div className="space-y-6">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <h1 className="text-2xl font-semibold text-slate-900">Stock on hand</h1>
        <Link to="/store/ledger" className="text-sm font-medium text-brand-700 hover:underline">Stock ledger →</Link>
      </div>

      {low.data && low.data.length > 0 && (
        <Card title={`Below reorder level (${low.data.length})`}>
          <DataTable
            rows={low.data.map((l) => ({ ...l, id: l.materialId }))}
            columns={[
              { header: 'Material', cell: (l) => <span><span className="font-medium">{l.materialCode}</span> · {l.materialName}</span> },
              { header: 'On hand', cell: (l) => `${qty(l.quantity)} ${l.baseUomCode}`, className: 'text-right' },
              { header: 'Reorder level', cell: (l) => qty(l.reorderLevel), className: 'text-right' },
              { header: 'Short by', cell: (l) => <span className="font-medium text-red-700">{qty(l.shortfall)}</span>, className: 'text-right' },
            ]}
          />
        </Card>
      )}

      <Card
        title={balances.data ? `${balances.data.total} stock lines · value on this page ₹${money(total)}` : ''}
        actions={
          <div className="flex flex-wrap gap-2">
            <Select aria-label="Store" className="w-44" value={store} onChange={(e) => { setStore(e.target.value); setPage(1) }}>
              <option value="">All stores</option>
              {stores.data?.items.map((s) => <option key={s.id} value={s.id}>{s.code} · {s.name}</option>)}
            </Select>
            <Input placeholder="Material or batch" value={search} onChange={(e) => { setSearch(e.target.value); setPage(1) }} className="w-48" />
          </div>
        }
      >
        <DataTable
          rows={balances.data?.items.map((b) => ({ ...b, id: `${b.materialId}-${b.warehouseId}-${b.locationId}-${b.batchNo}` }))}
          loading={balances.isLoading}
          empty="No stock yet. Post an opening stock or a receipt."
          columns={[
            { header: 'Material', cell: (b) => <Link className="text-brand-700 hover:underline" to={`/store/ledger?materialId=${b.materialId}&warehouseId=${b.warehouseId}`}><span className="font-medium">{b.materialCode}</span> · {b.materialName}</Link> },
            { header: 'Store', cell: (b) => [b.warehouseCode, locationCode(b)].filter(Boolean).join(' / ') },
            { header: 'Batch', cell: (b) => b.batchNo ?? '–', className: 'hidden md:table-cell' },
            { header: 'Qty', cell: (b) => <span className={b.quantity < 0 ? 'text-red-700' : ''}>{qty(b.quantity)} {b.baseUomCode}</span>, className: 'text-right whitespace-nowrap' },
            { header: 'Avg cost', cell: (b) => money(b.averageCost), className: 'text-right hidden md:table-cell' },
            { header: 'Value', cell: (b) => money(b.value), className: 'text-right' },
          ]}
        />
        {balances.data && <Pager page={page} pageSize={balances.data.pageSize} total={balances.data.total} onPage={setPage} />}
      </Card>
    </div>
  )
}
