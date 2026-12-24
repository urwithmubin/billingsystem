import { useQuery } from '@tanstack/react-query'
import { api } from '../../lib/api'
import { useList } from '../../lib/options'
import { count, date, money } from '../../lib/format'
import { useUrlFilters } from '../../components/ListFilters'
import { DataTable } from '../../components/DataTable'
import { Card, Field, Input, Select, Tabs } from '../../components/ui'
import { ReportHeader, Totals } from './ReportHeader'

type Statement = {
  partyId: string; partyCode: string; partyName: string; from: string; to: string; opening: number; debits: number; credits: number; closing: number
  lines: { date: string; type: string; documentNo: string | null; detail: string; debit: number; credit: number; balance: number }[]
}

/** Customer and vendor statements of account with a running balance (PRD section 29). */
export function StatementPage() {
  const filters = useUrlFilters()
  const vendor = filters.get('party') === 'vendor'
  const customers = useList('/customers')
  const vendors = useList('/vendors')
  const partyId = filters.get('id')
  const query = new URLSearchParams({ [vendor ? 'vendorId' : 'customerId']: partyId })
  for (const key of ['from', 'to']) if (filters.get(key)) query.set(key, filters.get(key))
  const path = `/reports/${vendor ? 'vendor' : 'customer'}-statement?${query}`
  const data = useQuery({ queryKey: ['statement', path], queryFn: () => api<Statement>(path), enabled: !!partyId })
  const s = data.data
  const list = vendor ? vendors : customers

  return (
    <div className="space-y-6">
      <ReportHeader
        title={s ? `Statement for ${s.partyName}` : vendor ? 'Vendor statement' : 'Customer statement'}
        subtitle={s ? `${date(s.from)} to ${date(s.to)}. ${vendor ? 'A positive balance is what we owe the vendor.' : 'A positive balance is what the customer owes us.'}` : 'Pick a party to see every invoice, receipt, credit note, bill and payment with a running balance.'}
        path={partyId ? path : undefined}
        fileName={s ? `statement-${s.partyCode}` : undefined}
      />
      <Tabs label="Statement for" value={vendor ? 'vendor' : ''} onChange={(k) => filters.set('party', k)} items={[['', 'Customer'], ['vendor', 'Vendor']]} />
      <div className="filter-bar">
        <Field label={vendor ? 'Vendor' : 'Customer'}>
          <Select className="w-64" value={list.some((x) => x.id === partyId) ? partyId : ''} onChange={(e) => filters.set('id', e.target.value)}>
            <option value="">Select…</option>
            {list.map((x) => <option key={x.id} value={x.id}>{x.code} · {x.legalName}</option>)}
          </Select>
        </Field>
        <Field label="From"><Input type="date" value={filters.get('from')} onChange={(e) => filters.set('from', e.target.value)} /></Field>
        <Field label="To"><Input type="date" value={filters.get('to')} onChange={(e) => filters.set('to', e.target.value)} /></Field>
      </div>

      {partyId && (
        <Card title={s ? count(s.lines.length, 'entry', 'entries') : 'Entries'}>
          <DataTable
            rows={s?.lines.map((l, i) => ({ ...l, id: String(i) }))}
            loading={data.isLoading} error={data.isError}
            empty="Nothing in this period."
            columns={[
              { header: 'Date', cell: (l) => date(l.date), className: 'whitespace-nowrap' },
              { header: 'Type', cell: (l) => l.type },
              { header: 'Number', cell: (l) => <span className="whitespace-nowrap">{l.documentNo ?? ''}</span> },
              { header: 'Detail', cell: (l) => l.detail, className: 'hidden md:table-cell' },
              { header: 'Debit', cell: (l) => (l.debit ? money(l.debit) : ''), className: 'text-right' },
              { header: 'Credit', cell: (l) => (l.credit ? money(l.credit) : ''), className: 'text-right' },
              { header: 'Balance', cell: (l) => <span className="font-medium">{money(l.balance)}</span>, className: 'text-right' },
            ]}
          />
          {s && <Totals cells={[['Opening', money(s.opening)], ['Debits', money(s.debits)], ['Credits', money(s.credits)], ['Closing balance', money(s.closing)]]} />}
        </Card>
      )}
    </div>
  )
}
