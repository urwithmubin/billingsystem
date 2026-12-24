import { useQuery } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { api } from '../lib/api'
import { money, qty } from '../lib/format'
import { AgeingSplit } from '../components/AgeingSplit'
import { Card, PageState, Stat } from '../components/ui'

type Tile = { key: string; label: string; count: number; amount: number; link: string }
type Finance = {
  invoices: Tile[]; notDue: number; days1To30: number; days31To60: number; days61To90: number; over90: number
  billedThisMonth: number; collectedThisMonth: number; creditedThisMonth: number; payables: Tile[]
  outputTax: number; inputTax: number; tdsReceivable: number; tdsPayable: number
}
type Store = {
  stockValue: number; itemsInStock: number; lowStockCount: number
  thisMonth: { key: string; label: string; count: number; value: number }[]
  lowStock: { materialId: string; code: string; name: string; onHand: number; reorderLevel: number }[]
  warehouses: { warehouseId: string; code: string; name: string; value: number; items: number }[]
  topConsumption: { projectCode: string; materialCode: string; materialName: string; quantity: number; value: number }[]
}

const documents = (n: number) => `${n} ${n === 1 ? 'document' : 'documents'}`

function TileLink({ tile, warn }: { tile: Tile; warn?: boolean }) {
  return <Stat label={tile.label} value={`₹${money(tile.amount)}`} note={documents(tile.count)} to={tile.link} tone={warn && tile.count > 0 ? 'bad' : undefined} />
}

/** A smaller figure inside a card. */
function Figure({ label, value, note }: { label: string; value: string; note?: string }) {
  return (
    <div>
      <dt className="text-sm text-muted">{label}</dt>
      <dd className="mt-0.5 text-base font-semibold tabular-nums text-ink">{value}</dd>
      {note && <dd className="text-xs text-muted">{note}</dd>}
    </div>
  )
}

/** Finance view (PRD section 24): invoice pipeline, receivables ageing, payables, this month's tax. Tiles open the matching list. */
export function FinanceDashboard() {
  const data = useQuery({ queryKey: ['dashboard', 'finance'], queryFn: () => api<Finance>('/dashboard/finance') })
  const d = data.data
  if (!d) return <PageState error={data.isError && 'The finance dashboard could not be loaded.'} />
  const ageing = [
    { label: 'Not due', value: d.notDue, fill: 'bg-fill-calm' }, { label: '1 to 30 days', value: d.days1To30, fill: 'bg-fill-warn' },
    { label: '31 to 60 days', value: d.days31To60, fill: 'bg-fill-high' }, { label: '61 to 90 days', value: d.days61To90, fill: 'bg-fill-bad' },
    { label: 'Over 90 days', value: d.over90, fill: 'bg-bad-strong' },
  ]
  return (
    <div className="space-y-6">
      <div className="stat-strip sm:grid-cols-2 xl:grid-cols-5">{d.invoices.map((t) => <TileLink key={t.key} tile={t} warn={t.key === 'overdue'} />)}</div>
      <div className="grid gap-6 lg:grid-cols-2">
        <Card title="Receivables ageing" actions={<Link to="/sales/receivables" className="text-sm link">Open receivables</Link>}>
          <AgeingSplit segments={ageing} />
        </Card>
        <Card title="This month">
          <dl className="grid grid-cols-2 gap-5 sm:grid-cols-3">
            <Figure label="Billed (before tax)" value={`₹${money(d.billedThisMonth)}`} />
            <Figure label="Collected" value={`₹${money(d.collectedThisMonth)}`} />
            <Figure label="Credit notes" value={`₹${money(d.creditedThisMonth)}`} />
            <Figure label="Output GST" value={`₹${money(d.outputTax)}`} />
            <Figure label="Input GST" value={`₹${money(d.inputTax)}`} note={`Net ₹${money(d.outputTax - d.inputTax)}`} />
            <Figure label="TDS" value={`₹${money(d.tdsReceivable)}`} note={`deducted by customers, ₹${money(d.tdsPayable)} by us`} />
          </dl>
          <Link to="/reports/tax" className="mt-4 inline-block text-sm link">Open tax summary</Link>
        </Card>
      </div>
      <div>
        <h2 className="mb-3 text-[15px] font-semibold text-ink">Payables and claims</h2>
        <div className="stat-strip sm:grid-cols-2 xl:grid-cols-4">{d.payables.map((t) => <TileLink key={t.key} tile={t} />)}</div>
      </div>
    </div>
  )
}

/** Store view (PRD section 24): stock value, movements this month, low stock, value by store, top project consumption. */
export function StoreDashboard() {
  const data = useQuery({ queryKey: ['dashboard', 'store'], queryFn: () => api<Store>('/dashboard/store') })
  const d = data.data
  if (!d) return <PageState error={data.isError && 'The store dashboard could not be loaded.'} />
  return (
    <div className="space-y-6">
      <div className="stat-strip sm:grid-cols-3">
        <Stat to="/store/stock" label="Stock value" value={`₹${money(d.stockValue)}`} note={`${d.itemsInStock} materials in stock`} />
        <Stat to="/store/stock?low=true" label="Below reorder level" value={d.lowStockCount} note="materials" tone={d.lowStockCount ? 'warn' : undefined} />
        <Stat to="/store/ledger" label="Issued to projects this month" value={`₹${money(d.thisMonth.find((m) => m.key === 'issues')?.value ?? 0)}`} note="from the stock ledger" />
      </div>
      <Card title="Movements this month" actions={<Link to="/store/documents" className="text-sm link">All transactions</Link>}>
        <dl className="grid grid-cols-2 gap-5 sm:grid-cols-3 lg:grid-cols-6">
          {d.thisMonth.map((m) => <Figure key={m.key} label={m.label} value={`₹${money(m.value)}`} note={documents(m.count)} />)}
        </dl>
      </Card>
      <div className="grid gap-6 lg:grid-cols-2">
        <Card title="Low stock">
          {d.lowStock.length === 0 ? <p className="text-sm text-muted">Everything is above its reorder level.</p> : (
            <ul className="divide-y divide-rule text-sm">
              {d.lowStock.map((m) => (
                <li key={m.materialId} className="flex justify-between gap-3 py-2">
                  <span><span className="font-medium">{m.code}</span> <span className="text-muted">{m.name}</span></span>
                  <span className="tabular-nums"><span className="font-medium text-warn">{qty(m.onHand)}</span> / {qty(m.reorderLevel)}</span>
                </li>
              ))}
            </ul>
          )}
        </Card>
        <Card title="Value by store">
          {d.warehouses.length === 0 ? <p className="text-sm text-muted">No stock yet.</p> : (
            <ul className="divide-y divide-rule text-sm">
              {d.warehouses.map((w) => (
                <li key={w.warehouseId} className="flex justify-between gap-3 py-2">
                  <span><span className="font-medium">{w.code}</span> <span className="text-muted">{w.name}, {w.items} materials</span></span>
                  <span className="tabular-nums">₹{money(w.value)}</span>
                </li>
              ))}
            </ul>
          )}
        </Card>
      </div>
      <Card title="Top consumption by project this month">
        {d.topConsumption.length === 0 ? <p className="text-sm text-muted">Nothing issued to projects this month.</p> : (
          <ul className="divide-y divide-rule text-sm">
            {d.topConsumption.map((c, i) => (
              <li key={i} className="flex justify-between gap-3 py-2">
                <span><span className="mr-2 font-medium">{c.projectCode}</span>{c.materialCode} <span className="text-muted">{c.materialName}</span></span>
                <span className="tabular-nums">{qty(c.quantity)} <span className="ml-3 inline-block min-w-24 text-right">₹{money(c.value)}</span></span>
              </li>
            ))}
          </ul>
        )}
      </Card>
    </div>
  )
}
