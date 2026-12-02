import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { Link } from 'react-router-dom'
import { api } from '../../lib/api'
import { date, money } from '../../lib/format'
import { DataTable } from '../../components/DataTable'
import { Card } from '../../components/ui'
import type { Receivable } from './salesTypes'

type Ageing = { customerId: string; customerCode: string; customerName: string; notDue: number; days1To30: number; days31To60: number; days61To90: number; over90: number; total: number; unallocated: number }

export function ReceivablesPage() {
  const [customer, setCustomer] = useState<string | null>(null)
  const ageing = useQuery({ queryKey: ['/receivables', 'ageing'], queryFn: () => api<Ageing[]>('/receivables/ageing') })
  const open = useQuery({ queryKey: ['/receivables', customer], queryFn: () => api<Receivable[]>(`/receivables${customer ? `?customerId=${customer}` : ''}`) })
  const sum = (k: keyof Ageing) => (ageing.data ?? []).reduce((s, a) => s + (a[k] as number), 0)

  return (
    <div className="space-y-6">
      <h1 className="text-2xl font-semibold text-slate-900">Receivables</h1>
      <div className="grid gap-4 sm:grid-cols-3 lg:grid-cols-6">
        {([['Total due', 'total'], ['Not yet due', 'notDue'], ['1–30 days', 'days1To30'], ['31–60 days', 'days31To60'], ['61–90 days', 'days61To90'], ['Over 90 days', 'over90']] as const).map(([label, key]) => (
          <div key={key} className="rounded-lg border border-slate-200 bg-white p-4 shadow-xs">
            <div className="text-xs text-slate-500">{label}</div>
            <div className={`mt-1 text-lg font-semibold tabular-nums ${key === 'over90' && sum(key) > 0 ? 'text-red-700' : 'text-slate-900'}`}>₹{money(sum(key))}</div>
          </div>
        ))}
      </div>
      <Card title="Ageing by customer">
        <DataTable
          rows={ageing.data?.map((a) => ({ ...a, id: a.customerId }))}
          loading={ageing.isLoading}
          empty="Nothing outstanding."
          onRowClick={(a) => setCustomer(a.customerId === customer ? null : a.customerId)}
          columns={[
            { header: 'Customer', cell: (a) => <span className={a.customerId === customer ? 'font-semibold' : ''}>{a.customerName}</span> },
            { header: 'Not due', cell: (a) => money(a.notDue), className: 'text-right hidden md:table-cell' },
            { header: '1–30', cell: (a) => money(a.days1To30), className: 'text-right hidden md:table-cell' },
            { header: '31–60', cell: (a) => money(a.days31To60), className: 'text-right hidden lg:table-cell' },
            { header: '61–90', cell: (a) => money(a.days61To90), className: 'text-right hidden lg:table-cell' },
            { header: '90+', cell: (a) => money(a.over90), className: 'text-right' },
            { header: 'Total', cell: (a) => <span className="font-medium">{money(a.total)}</span>, className: 'text-right' },
            { header: 'Advance', cell: (a) => (a.unallocated ? money(a.unallocated) : '–'), className: 'text-right hidden md:table-cell' },
          ]}
        />
      </Card>
      <Card title={customer ? 'Open invoices for the selected customer' : 'Open invoices'}>
        <DataTable
          rows={open.data?.map((r) => ({ ...r, id: r.invoiceId }))}
          loading={open.isLoading}
          empty="No open invoices."
          columns={[
            { header: 'Invoice', cell: (r) => <Link className="text-brand-700 hover:underline" to={`/sales/invoices/${r.invoiceId}`}>{r.invoiceNo}</Link> },
            { header: 'Customer', cell: (r) => r.customerName },
            { header: 'Due date', cell: (r) => date(r.dueDate), className: 'whitespace-nowrap' },
            { header: 'Overdue', cell: (r) => (r.daysOverdue > 0 ? <span className="text-red-700">{r.daysOverdue} days</span> : '–') },
            { header: 'Outstanding', cell: (r) => money(r.outstanding), className: 'text-right' },
          ]}
        />
      </Card>
    </div>
  )
}
