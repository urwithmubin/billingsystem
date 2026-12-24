import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { Link } from 'react-router-dom'
import { api } from '../../lib/api'
import { date, money } from '../../lib/format'
import { DataTable } from '../../components/DataTable'
import { Button, Card, PageHeader, SettlementStrip, Stat, cx } from '../../components/ui'
import type { Receivable } from './salesTypes'

type Ageing = { customerId: string; customerCode: string; customerName: string; notDue: number; days1To30: number; days31To60: number; days61To90: number; over90: number; total: number; unallocated: number }

const buckets = [
  ['Not yet due', 'notDue', 'bg-fill-calm'], ['1 to 30 days', 'days1To30', 'bg-fill-warn'], ['31 to 60 days', 'days31To60', 'bg-fill-high'],
  ['61 to 90 days', 'days61To90', 'bg-fill-bad'], ['Over 90 days', 'over90', 'bg-bad-strong'],
] as const

export function ReceivablesPage() {
  const [customer, setCustomer] = useState<string | null>(null)
  const ageing = useQuery({ queryKey: ['/receivables', 'ageing'], queryFn: () => api<Ageing[]>('/receivables/ageing') })
  const open = useQuery({ queryKey: ['/receivables', customer], queryFn: () => api<Receivable[]>(`/receivables${customer ? `?customerId=${customer}` : ''}`) })
  const sum = (k: keyof Ageing) => (ageing.data ?? []).reduce((s, a) => s + (a[k] as number), 0)

  return (
    <div className="space-y-6">
      <PageHeader title="Receivables" />
      <section className="rounded-card border border-rule bg-surface shadow-card">
        <div className="space-y-4 p-5">
          <Stat label="Total due" value={ageing.data && `₹${money(sum('total'))}`} />
          <SettlementStrip label="Receivables by age" segments={buckets.map(([label, key, fill]) => ({ label, value: sum(key), fill }))} />
        </div>
        <dl className="grid gap-x-6 gap-y-4 border-t border-rule px-5 py-4 text-sm sm:grid-cols-3 lg:grid-cols-5">
          {buckets.map(([label, key, fill]) => (
            <div key={key} className="flex justify-between gap-3 sm:block">
              <dt className="flex items-center gap-2 text-muted"><span aria-hidden className={cx('h-3 w-1 rounded-sm', fill)} />{label}</dt>
              <dd className={cx('font-semibold tabular-nums sm:mt-1 sm:text-base', key === 'over90' && sum(key) > 0 ? 'text-bad' : 'text-ink')}>₹{money(sum(key))}</dd>
            </div>
          ))}
        </dl>
      </section>
      <Card title="Ageing by customer">
        <DataTable
          rows={ageing.data?.map((a) => ({ ...a, id: a.customerId }))}
          loading={ageing.isLoading} error={ageing.isError}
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
      <Card title={customer ? 'Open invoices for the selected customer' : 'Open invoices'} actions={customer && <Button variant="ghost" onClick={() => setCustomer(null)}>Show all customers</Button>}>
        <DataTable
          rows={open.data?.map((r) => ({ ...r, id: r.invoiceId }))}
          loading={open.isLoading} error={open.isError}
          empty="No open invoices."
          columns={[
            { header: 'Invoice', cell: (r) => <Link className="link" to={`/sales/invoices/${r.invoiceId}`}>{r.invoiceNo}</Link> },
            { header: 'Customer', cell: (r) => r.customerName },
            { header: 'Due date', cell: (r) => date(r.dueDate), className: 'whitespace-nowrap' },
            { header: 'Overdue', cell: (r) => (r.daysOverdue > 0 ? <span className="text-bad">{r.daysOverdue} days</span> : '–') },
            { header: 'Outstanding', cell: (r) => money(r.outstanding), className: 'text-right' },
          ]}
        />
      </Card>
    </div>
  )
}
