import { useQuery } from '@tanstack/react-query'
import { api } from '../../lib/api'
import { useList } from '../../lib/options'
import { count, date, money, today } from '../../lib/format'
import { useUrlFilters } from '../../components/ListFilters'
import { DataTable } from '../../components/DataTable'
import { Card, Field, Input, Select, Tabs } from '../../components/ui'
import { Banks, Block, Items, KeyValues, PartyBlock, PrintSheet, Signatures, type Party, type PrintBankAccount } from '../../print/PrintSheet'
import { ReportHeader, Totals } from './ReportHeader'

type Statement = {
  partyId: string; partyCode: string; partyName: string; from: string; to: string; opening: number; debits: number; credits: number; closing: number
  lines: { date: string; type: string; documentNo: string | null; detail: string; debit: number; credit: number; balance: number }[]
  companyIds: string[]; party: Party | null; bankAccounts: PrintBankAccount[] | null
}

type Kind = '' | 'vendor' | 'employee'
type Wording = { one: string; path: string; label: string; balance: string; printed: string; due: [owed: string, settled: string, reversed: string] }

/** What changes between the three kinds of statement. Customers owe us; we owe vendors and employees. */
const kinds: Record<Kind, Wording> = {
  '': { one: 'customer', path: '/customers', label: 'Customer', balance: 'A positive balance is what the customer owes us.', printed: 'A positive balance is what you owe us.', due: ['Balance due', 'Balance', 'Balance in your favour'] },
  vendor: { one: 'vendor', path: '/vendors', label: 'Vendor', balance: 'A positive balance is what we owe the vendor.', printed: 'A positive balance is what we owe you.', due: ['Balance payable to you', 'Balance', 'Balance due to us'] },
  employee: { one: 'employee', path: '/employees', label: 'Employee', balance: 'A positive balance is what we owe the employee; a negative one is an advance not yet settled.', printed: 'A positive balance is what we owe you.', due: ['Balance payable to you', 'Balance', 'Balance due to us'] },
}

/** Customer, vendor and employee statements of account with a running balance (PRD section 29). */
export function StatementPage() {
  const filters = useUrlFilters()
  const kind = (filters.get('party') in kinds ? filters.get('party') : '') as Kind
  const k = kinds[kind]
  const list = useList(k.path)
  const partyId = filters.get('id')
  const query = new URLSearchParams({ [`${k.one}Id`]: partyId })
  for (const key of ['from', 'to']) if (filters.get(key)) query.set(key, filters.get(key))
  const path = `/reports/${k.one}-statement?${query}`
  const data = useQuery({ queryKey: ['statement', path], queryFn: () => api<Statement>(path), enabled: !!partyId })
  const s = data.data

  return (
    <>
      {s && <div className="hidden print:block"><StatementSheet s={s} k={k} /></div>}
      <div className="space-y-6 print:hidden">
        <ReportHeader
          ownSheet={!!s}
          title={s ? `Statement for ${s.partyName}` : `${k.label} statement`}
          subtitle={s ? `${date(s.from)} to ${date(s.to)}. ${k.balance}` : 'Pick a party to see every invoice, receipt, credit note, bill, claim and payment with a running balance.'}
          path={partyId ? path : undefined}
          fileName={s ? `statement-${s.partyCode}` : undefined}
        />
        <Tabs label="Statement for" value={kind} onChange={(party) => filters.setAll({ party, id: '' })} items={[['', 'Customer'], ['vendor', 'Vendor'], ['employee', 'Employee']]} />
        <div className="filter-bar">
          <Field label={k.label}>
            <Select className="w-64" value={list.some((x) => x.id === partyId) ? partyId : ''} onChange={(e) => filters.set('id', e.target.value)}>
              <option value="">Select…</option>
              {list.map((x) => <option key={x.id} value={x.id}>{x.code} · {x.legalName ?? x.name}</option>)}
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
    </>
  )
}

/** The statement as it is sent to the customer, vendor or employee. */
function StatementSheet({ s, k }: { s: Statement; k: Wording }) {
  const due = k.due[s.closing > 0 ? 0 : s.closing < 0 ? 2 : 1]
  return (
    <PrintSheet companyIds={s.companyIds} title="Statement of account" footer={`statement for ${s.partyCode}. Printed on ${date(today())}`}>
      <div className="parties">
        {s.party ? <PartyBlock title={k.label} party={s.party} /> : <section className="party"><h3>{k.label}</h3><p className="name">{s.partyName}</p></section>}
        <section className="party">
          <KeyValues className="wide" rows={[[`${k.label} code`, s.partyCode], ['Period', `${date(s.from)} to ${date(s.to)}`],
            ['Opening balance', money(s.opening)], ['Debits', money(s.debits)], ['Credits', money(s.credits)]]} />
          <p className="due"><span>{due}</span><b>₹{money(Math.abs(s.closing))}</b></p>
        </section>
      </div>
      <Items rows={s.lines} total columns={[
        { header: 'Date', cell: (l) => date(l.date) },
        { header: 'Type', cell: (l) => l.type },
        { header: 'Number', cell: (l) => l.documentNo },
        { header: 'Detail', cell: (l) => l.detail, grow: true, total: 'Closing balance' },
        { header: 'Debit', cell: (l) => (l.debit ? money(l.debit) : ''), align: 'right', total: money(s.debits) },
        { header: 'Credit', cell: (l) => (l.credit ? money(l.credit) : ''), align: 'right', total: money(s.credits) },
        { header: 'Balance', cell: (l) => <b>{money(l.balance)}</b>, align: 'right', total: money(s.closing) },
      ]} />
      <Block ruled><p>{k.printed} Please tell us about any difference in this statement.</p></Block>
      <Banks accounts={s.bankAccounts} />
      <Signatures labels={[`Confirmed by ${k.one}`]} companyId={s.companyIds.length === 1 ? s.companyIds[0] : undefined} />
    </PrintSheet>
  )
}
