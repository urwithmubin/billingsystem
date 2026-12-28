import { useState } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { count, date, money } from '../../lib/format'
import { useUrlFilters } from '../../components/ListFilters'
import { DataTable } from '../../components/DataTable'
import { Alert, Button, Card, Field, ListCard, Notice, SearchInput, Select, Tabs } from '../../components/ui'
import { ReportHeader, Totals } from '../reports/ReportHeader'
import { AccountOptions, CompanyFilter, PeriodFilter, ProjectFilter } from './FinanceParts'
import { documentLink, drCr, ledgerLink, natures, partyKinds, problemOf, queryOf, useChart, useFinance, useScope, type Account, type ChartOfAccounts, type Nature, type PartyKind, type PartyOption } from './financeTypes'

type Line = { date: string; voucherType: string; documentNo: string; particulars: string; narration: string | null; debit: number; credit: number; balance: number; sourceType: string; openId: string }
type Ledger = {
  accountId: string; code: string; name: string; group: string; nature: Nature; partyKind: PartyKind | null; isMoney: boolean; partyName: string | null; from: string; to: string
  opening: number; debit: number; credit: number; closing: number; count: number; shown: number; lines: Line[]
}
type PartyBalance = { partyId: string; code: string; name: string; opening: number; debit: number; credit: number; closing: number }

/** One account: its entries with a running balance, or for customers, vendors and employees the balance of each. Without an account, the list to pick from. */
export function LedgerPage() {
  const filters = useUrlFilters()
  return filters.get('accountId') ? <AccountLedger key={filters.get('accountId')} /> : <LedgerList />
}

function LedgerList() {
  const navigate = useNavigate()
  const filters = useUrlFilters()
  const [search, setSearch] = useState('')
  const data = useFinance<ChartOfAccounts>('/accounts?balances=true')
  const nature = filters.get('nature')
  const term = search.trim().toLowerCase()
  const rows = data.data?.accounts.filter((a) => (!nature || String(a.nature) === nature) && (!term || `${a.code} ${a.name} ${a.groupName}`.toLowerCase().includes(term)))
  return (
    <div className="space-y-6">
      <ReportHeader title="Ledgers" subtitle="Pick an account to see its entries. Balances are as of today, for all companies." path="/finance/accounts?balances=true" fileName="ledger-balances" endsToday />
      <ListCard
        tabs={<Tabs label="Kind of account" value={nature} onChange={(v) => filters.set('nature', v)} items={[['', 'All'], ...Object.entries(natures)]} />}
        search={<SearchInput placeholder="Code, account or group" value={search} onChange={(e) => setSearch(e.target.value)} />}
        count={rows ? count(rows.length, 'account') : ''}
      >
        {data.isError ? <Alert>{problemOf(data.error)}</Alert> : (
          <DataTable<Account> rows={rows} loading={data.isLoading} empty="No accounts match." onRowClick={(a) => navigate(ledgerLink(a.id, {}))}
            columns={[
              { header: 'Code', cell: (a) => <span className="font-medium text-accent-700">{a.code}</span> },
              { header: 'Account', cell: (a) => a.name },
              { header: 'Group', cell: (a) => a.groupName, className: 'hidden md:table-cell' },
              { header: 'Balance', cell: (a) => drCr(a.balance ?? 0), className: 'text-right' },
            ]} />
        )}
      </ListCard>
    </div>
  )
}

function AccountLedger() {
  const navigate = useNavigate()
  const filters = useUrlFilters()
  const accountId = filters.get('accountId')
  const partyId = filters.get('partyId')
  const chart = useChart()
  const account = chart.data?.accounts.find((a) => a.id === accountId)
  const party = account?.partyKind ? partyKinds[account.partyKind] : null
  const byParty = !!party && !partyId && filters.get('view') !== 'entries'
  const parties = useFinance<PartyOption[]>(`/parties/${account?.partyKind}`, !!party).data ?? []
  const query = queryOf(filters, ['accountId', 'partyId', 'projectId', 'companyId', 'from', 'to'])
  const path = byParty ? `/party-balances?${queryOf(filters, ['accountId', 'companyId', 'from', 'to'])}` : `/ledger?${query}`
  const ledger = useFinance<Ledger>(`/ledger?${query}`, !!account && !byParty)
  const balances = useFinance<PartyBalance[]>(path, !!account && byParty)
  const l = byParty ? undefined : ledger.data
  const partyName = parties.find((p) => p.id === partyId)?.name
  const name = [account?.name, partyName].filter(Boolean).join(', ')
  const scope = [useScope(filters), byParty && `By ${party.one}`].filter(Boolean).join('. ')
  const error = chart.error ?? (byParty ? balances.error : ledger.error) ?? (chart.data && !account ? new Error() : null)
  const sum = (key: 'opening' | 'debit' | 'credit' | 'closing') => balances.data?.reduce((s, r) => s + Math.round(r[key] * 100), 0) ?? 0

  return (
    <div className="space-y-6">
      <ReportHeader title={name ? `Ledger: ${name}` : 'Ledger'} path={account ? `/finance${path}` : undefined} fileName={account ? `ledger-${account.code}` : undefined} scope={scope}
        subtitle={<>
          {account && `${account.code}, ${account.groupName}. `}
          <Link className="link" to="/finance/ledgers">All ledgers</Link>
        </>} defaultFrom={l?.from} endsToday>
        {account?.isMoney && <Button variant="secondary" onClick={() => navigate(`/finance/reconciliation?accountId=${accountId}`)}>Reconcile</Button>}
        {party && partyId && <Button variant="secondary" onClick={() => navigate(`/reports/statements?${new URLSearchParams({ ...(party.statement && { party: party.statement }), id: partyId })}`)}>Statement of account</Button>}
      </ReportHeader>
      <div className="filter-bar">
        <Field label="Account">
          <Select className="sm:w-64" value={account ? accountId : ''} onChange={(e) => filters.setAll({ accountId: e.target.value, partyId: '', view: '' })}>
            {!account && <option value="">Select…</option>}
            <AccountOptions chart={chart.data} include={() => true} />
          </Select>
        </Field>
        {party && (
          <Field label={party.one[0].toUpperCase() + party.one.slice(1)}>
            <Select className="sm:w-56" value={partyId} onChange={(e) => filters.set('partyId', e.target.value)}>
              <option value="">All {party.many}</option>
              {parties.map((p) => <option key={p.id} value={p.id}>{p.code} · {p.name}</option>)}
            </Select>
          </Field>
        )}
        <PeriodFilter filters={filters} usual="This year so far" />
        <CompanyFilter filters={filters} />
        {!byParty && <ProjectFilter filters={filters} />}
      </div>
      {party && !partyId && <Tabs label="View" value={byParty ? '' : 'entries'} onChange={(v) => filters.set('view', v)} items={[['', `Balance by ${party.one}`], ['entries', 'All entries']]} />}

      {error ? <Alert>{problemOf(error)}</Alert> : byParty ? (
        <Card title={balances.data ? count(balances.data.length, party.one, party.many) : 'Balances'}>
          <DataTable rows={balances.data?.map((r) => ({ ...r, id: r.partyId }))} loading={balances.isLoading} empty={`No ${party.many} have entries up to this date.`}
            columns={[
              { header: party.one[0].toUpperCase() + party.one.slice(1), cell: (r) => <><button type="button" className="link text-left" onClick={() => filters.set('partyId', r.partyId)}>{r.name}</button><span className="ml-2 text-xs text-muted">{r.code}</span></> },
              { header: 'Opening', cell: (r) => drCr(r.opening), className: 'text-right hidden md:table-cell' },
              { header: 'Debit', cell: (r) => money(r.debit), className: 'text-right hidden md:table-cell' },
              { header: 'Credit', cell: (r) => money(r.credit), className: 'text-right hidden md:table-cell' },
              { header: 'Balance', cell: (r) => <span className="font-medium">{drCr(r.closing)}</span>, className: 'text-right' },
            ]} />
          {!!balances.data?.length && <Totals cells={[['Opening', drCr(sum('opening') / 100)], ['Debits', money(sum('debit') / 100)], ['Credits', money(sum('credit') / 100)], ['Closing balance', drCr(sum('closing') / 100)]]} />}
        </Card>
      ) : (
        <>
          {l && l.shown < l.count && <Notice tone="warn">Showing the first {l.shown.toLocaleString('en-IN')} of {l.count.toLocaleString('en-IN')} entries. Totals cover them all. Pick a shorter period, or download the whole ledger in Excel.</Notice>}
          <Card title={l ? count(l.count, 'entry', 'entries') : 'Entries'}>
            <DataTable rows={l?.lines.map((x, i) => ({ ...x, id: String(i) }))} loading={ledger.isLoading || chart.isLoading} empty="Nothing in this period."
              columns={[
                { header: 'Date', cell: (r) => date(r.date), className: 'whitespace-nowrap max-sm:hidden' },
                { header: 'Voucher', cell: (r) => {
                  const to = documentLink(r.sourceType, r.openId)
                  return <>{to ? <Link className="link" to={to}>{r.documentNo}</Link> : r.documentNo}<span className="block text-xs text-muted">{r.voucherType}</span><span className="block text-xs text-muted sm:hidden">{date(r.date)}</span><span className="block text-ink-2 whitespace-normal sm:hidden">{r.particulars}</span></>
                }, className: 'whitespace-nowrap max-sm:pl-5' },
                { header: 'Particulars', cell: (r) => <>{r.particulars}{r.narration && <span className="block text-xs text-muted">{r.narration}</span>}</>, className: 'min-w-40 max-sm:hidden' },
                { header: 'Debit', cell: (r) => (r.debit ? money(r.debit) : ''), className: 'text-right' },
                { header: 'Credit', cell: (r) => (r.credit ? money(r.credit) : ''), className: 'text-right' },
                { header: 'Balance', cell: (r) => <span className="font-medium">{drCr(r.balance)}</span>, className: 'text-right' },
              ]} />
            {l && <Totals cells={[['Opening', drCr(l.opening)], ['Debits', money(l.debit)], ['Credits', money(l.credit)], ['Closing balance', drCr(l.closing)]]} />}
          </Card>
        </>
      )}
    </div>
  )
}
