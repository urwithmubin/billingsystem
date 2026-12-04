import { useQuery } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { api } from '../lib/api'
import { money, qty } from '../lib/format'
import { Card } from '../components/ui'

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

function TileLink({ tile, warn }: { tile: Tile; warn?: boolean }) {
  return (
    <Link to={tile.link} className="rounded-lg border border-slate-200 bg-white p-4 shadow-xs hover:border-brand-500">
      <p className="text-xs font-medium tracking-wide text-slate-500 uppercase">{tile.label}</p>
      <p className={`mt-1 text-xl font-semibold tabular-nums ${warn && tile.count > 0 ? 'text-red-700' : 'text-slate-900'}`}>₹{money(tile.amount)}</p>
      <p className="mt-0.5 text-xs text-slate-500">{tile.count} {tile.count === 1 ? 'document' : 'documents'} →</p>
    </Link>
  )
}

function Stat({ label, value, note }: { label: string; value: string; note?: string }) {
  return (
    <div>
      <dt className="text-xs tracking-wide text-slate-500 uppercase">{label}</dt>
      <dd className="mt-0.5 text-lg font-semibold tabular-nums text-slate-900">{value}</dd>
      {note && <dd className="text-xs text-slate-500">{note}</dd>}
    </div>
  )
}

/** Finance view (PRD section 24): invoice pipeline, receivables ageing, payables, this month's tax. Tiles open the matching list. */
export function FinanceDashboard() {
  const data = useQuery({ queryKey: ['dashboard', 'finance'], queryFn: () => api<Finance>('/dashboard/finance') })
  const d = data.data
  if (!d) return <p className="text-sm text-slate-500">{data.isError ? 'The finance dashboard could not be loaded.' : 'Loading…'}</p>
  const ageing: [string, number][] = [['Not due', d.notDue], ['1–30 days', d.days1To30], ['31–60 days', d.days31To60], ['61–90 days', d.days61To90], ['Over 90 days', d.over90]]
  const maxAge = Math.max(1, ...ageing.map(([, v]) => v))
  return (
    <div className="space-y-6">
      <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-5">{d.invoices.map((t) => <TileLink key={t.key} tile={t} warn={t.key === 'overdue'} />)}</div>
      <div className="grid gap-6 lg:grid-cols-2">
        <Card title="Receivables ageing" actions={<Link to="/sales/receivables" className="text-sm font-medium text-brand-700 hover:underline">Receivables →</Link>}>
          <ul className="space-y-2.5 text-sm">
            {ageing.map(([label, value], i) => (
              <li key={label} className="grid grid-cols-[110px_1fr_110px] items-center gap-3">
                <span className="text-slate-600">{label}</span>
                <span className="h-2 overflow-hidden rounded-full bg-slate-100">
                  <span className={`block h-full rounded-full ${i === 0 ? 'bg-slate-400' : i < 3 ? 'bg-amber-500' : 'bg-red-600'}`} style={{ width: `${(value / maxAge) * 100}%` }} />
                </span>
                <span className="text-right tabular-nums">{money(value)}</span>
              </li>
            ))}
          </ul>
        </Card>
        <Card title="This month">
          <dl className="grid grid-cols-2 gap-5 sm:grid-cols-3">
            <Stat label="Billed (before tax)" value={`₹${money(d.billedThisMonth)}`} />
            <Stat label="Collected" value={`₹${money(d.collectedThisMonth)}`} />
            <Stat label="Credit notes" value={`₹${money(d.creditedThisMonth)}`} />
            <Stat label="Output GST" value={`₹${money(d.outputTax)}`} />
            <Stat label="Input GST" value={`₹${money(d.inputTax)}`} note={`Net ₹${money(d.outputTax - d.inputTax)}`} />
            <Stat label="TDS" value={`₹${money(d.tdsReceivable)}`} note={`deducted by customers · ₹${money(d.tdsPayable)} by us`} />
          </dl>
          <Link to="/reports/tax" className="mt-4 inline-block text-sm font-medium text-brand-700 hover:underline">Tax summary →</Link>
        </Card>
      </div>
      <div>
        <h2 className="mb-3 text-sm font-semibold tracking-wide text-slate-500 uppercase">Payables and claims</h2>
        <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">{d.payables.map((t) => <TileLink key={t.key} tile={t} />)}</div>
      </div>
    </div>
  )
}

/** Store view (PRD section 24): stock value, movements this month, low stock, value by store, top project consumption. */
export function StoreDashboard() {
  const data = useQuery({ queryKey: ['dashboard', 'store'], queryFn: () => api<Store>('/dashboard/store') })
  const d = data.data
  if (!d) return <p className="text-sm text-slate-500">{data.isError ? 'The store dashboard could not be loaded.' : 'Loading…'}</p>
  return (
    <div className="space-y-6">
      <div className="grid gap-4 sm:grid-cols-3">
        <Link to="/store/stock" className="rounded-lg border border-slate-200 bg-white p-4 shadow-xs hover:border-brand-500">
          <p className="text-xs font-medium tracking-wide text-slate-500 uppercase">Stock value</p>
          <p className="mt-1 text-2xl font-semibold tabular-nums">₹{money(d.stockValue)}</p>
          <p className="text-xs text-slate-500">{d.itemsInStock} materials in stock →</p>
        </Link>
        <Link to="/store/stock?low=true" className="rounded-lg border border-slate-200 bg-white p-4 shadow-xs hover:border-brand-500">
          <p className="text-xs font-medium tracking-wide text-slate-500 uppercase">Below reorder level</p>
          <p className={`mt-1 text-2xl font-semibold tabular-nums ${d.lowStockCount ? 'text-amber-700' : ''}`}>{d.lowStockCount}</p>
          <p className="text-xs text-slate-500">materials →</p>
        </Link>
        <Link to="/store/ledger" className="rounded-lg border border-slate-200 bg-white p-4 shadow-xs hover:border-brand-500">
          <p className="text-xs font-medium tracking-wide text-slate-500 uppercase">Issued to projects this month</p>
          <p className="mt-1 text-2xl font-semibold tabular-nums">₹{money(d.thisMonth.find((m) => m.key === 'issues')?.value ?? 0)}</p>
          <p className="text-xs text-slate-500">Stock ledger →</p>
        </Link>
      </div>
      <Card title="Movements this month" actions={<Link to="/store/documents" className="text-sm font-medium text-brand-700 hover:underline">Transactions →</Link>}>
        <dl className="grid grid-cols-2 gap-5 sm:grid-cols-3 lg:grid-cols-6">
          {d.thisMonth.map((m) => <Stat key={m.key} label={m.label} value={`₹${money(m.value)}`} note={`${m.count} ${m.count === 1 ? 'document' : 'documents'}`} />)}
        </dl>
      </Card>
      <div className="grid gap-6 lg:grid-cols-2">
        <Card title="Low stock">
          {d.lowStock.length === 0 ? <p className="text-sm text-slate-500">Everything is above its reorder level.</p> : (
            <ul className="divide-y divide-slate-100 text-sm">
              {d.lowStock.map((m) => (
                <li key={m.materialId} className="flex justify-between gap-3 py-2">
                  <span><span className="font-medium">{m.code}</span> <span className="text-slate-500">{m.name}</span></span>
                  <span className="tabular-nums"><span className="font-medium text-amber-800">{qty(m.onHand)}</span> / {qty(m.reorderLevel)}</span>
                </li>
              ))}
            </ul>
          )}
        </Card>
        <Card title="Value by store">
          {d.warehouses.length === 0 ? <p className="text-sm text-slate-500">No stock yet.</p> : (
            <ul className="divide-y divide-slate-100 text-sm">
              {d.warehouses.map((w) => (
                <li key={w.warehouseId} className="flex justify-between gap-3 py-2">
                  <span><span className="font-medium">{w.code}</span> <span className="text-slate-500">{w.name} · {w.items} materials</span></span>
                  <span className="tabular-nums">₹{money(w.value)}</span>
                </li>
              ))}
            </ul>
          )}
        </Card>
      </div>
      <Card title="Top consumption by project this month">
        {d.topConsumption.length === 0 ? <p className="text-sm text-slate-500">Nothing issued to projects this month.</p> : (
          <ul className="divide-y divide-slate-100 text-sm">
            {d.topConsumption.map((c, i) => (
              <li key={i} className="flex justify-between gap-3 py-2">
                <span><span className="font-medium">{c.projectCode}</span> · {c.materialCode} <span className="text-slate-500">{c.materialName}</span></span>
                <span className="tabular-nums">{qty(c.quantity)} · ₹{money(c.value)}</span>
              </li>
            ))}
          </ul>
        )}
      </Card>
    </div>
  )
}
