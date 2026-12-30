import { useState } from 'react'
import { Link } from 'react-router-dom'
import { api, json } from '../../lib/api'
import { useAccess } from '../../lib/access'
import { useSave } from '../../lib/useSave'
import { count, date, money, today } from '../../lib/format'
import { useUrlFilters } from '../../components/ListFilters'
import { DataTable } from '../../components/DataTable'
import { Alert, Button, Card, Field, Input, Notice, Select, Stat } from '../../components/ui'
import { ReportHeader } from '../reports/ReportHeader'
import { AccountOptions, CompanyFilter } from './FinanceParts'
import { documentLink, figure, problemOf, queryOf, useChart, useFinance } from './financeTypes'

type Entry = {
  sourceType: string; sourceId: string; openId: string; date: string; voucherType: string; documentNo: string; particulars: string | null; narration: string | null; deposit: number; withdrawal: number; clearedOn: string | null
}
type Reconciliation = { accountId: string; accountName: string; asOf: string; bookBalance: number; depositsNotCleared: number; withdrawalsNotCleared: number; bankBalance: number; entries: Entry[] }

const keyOf = (e: Entry) => `${e.sourceType}|${e.sourceId}`

/** Matches the books with the bank's own statement: mark the day each entry reached the bank, and what is left explains the difference. */
export function ReconciliationPage() {
  const { can } = useAccess()
  const [edits, setEdits] = useState<Record<string, string>>({})
  const [statement, setStatement] = useState('')
  const discard = () => { setEdits({}); setStatement('') }
  const filters = useUrlFilters(discard)
  const chart = useChart()
  const accounts = chart.data?.accounts.filter((a) => a.isMoney) ?? []
  // Opens on the bank account the business uses most often: the first one linked to a bank, else the standard one.
  const accountId = filters.get('accountId') || (accounts.find((a) => a.bankAccountId) ?? accounts.find((a) => a.code === '1010') ?? accounts[0])?.id || ''
  const query = queryOf(filters, ['companyId', 'all'])
  if (filters.get('to')) query.set('asOf', filters.get('to'))
  query.set('accountId', accountId)
  const data = useFinance<Reconciliation>(`/bank-reconciliation?${query}`, !!accountId)
  const r = data.data
  const manage = can('finance.vouchers.manage')
  const changed = Object.keys(edits).length
  const save = useSave(() => api<void>('/finance/bank-reconciliation', json({
    accountId, items: r!.entries.filter((e) => keyOf(e) in edits).map((e) => ({ sourceType: e.sourceType, sourceId: e.sourceId, clearedOn: edits[keyOf(e)] || null })),
  }, 'PUT')), [['finance']], () => setEdits({}))
  const value = (e: Entry) => edits[keyOf(e)] ?? e.clearedOn ?? ''
  const asOf = r?.asOf ?? (filters.get('to') || today())

  // What the balances become with the dates typed so far, so that the difference can be watched before saving.
  const open = (r?.entries ?? []).filter((e) => !value(e) || value(e) > asOf)
  const pending = (key: 'deposit' | 'withdrawal') => open.reduce((s, e) => s + Math.round(e[key] * 100), 0)
  const bank = r ? Math.round(r.bookBalance * 100) - pending('deposit') + pending('withdrawal') : 0
  const difference = statement === '' ? null : Math.round(Number(statement) * 100) - bank
  const set = (e: Entry, day: string) => {
    const next = { ...edits, [keyOf(e)]: day }
    if (day === (e.clearedOn ?? '')) delete next[keyOf(e)]
    setEdits(next)
  }

  return (
    <div className="space-y-6">
      <ReportHeader title="Bank reconciliation" subtitle="Enter the date each entry appears on the bank statement. What has not reached the bank explains the difference." scope={r?.accountName} endsToday>
        {manage && <Button disabled={!changed || save.isPending} onClick={() => save.mutate(undefined)}>{changed ? `Save ${changed} change${changed === 1 ? '' : 's'}` : 'Save'}</Button>}
      </ReportHeader>
      <div className="filter-bar">
        <Field label="Account"><Select className="sm:w-64" value={accountId} onChange={(e) => filters.set('accountId', e.target.value)}><AccountOptions chart={chart.data} include={(a) => a.isMoney} /></Select></Field>
        <Field label="As of"><Input type="date" value={filters.get('to')} onChange={(e) => filters.set('to', e.target.value)} /></Field>
        <CompanyFilter filters={filters} />
        <label className="flex items-center gap-2 text-sm sm:pb-2"><input type="checkbox" checked={filters.get('all') === 'true'} onChange={(e) => filters.set('all', e.target.checked ? 'true' : '')} /> Show entries cleared in the last 60 days</label>
      </div>
      {save.problem && <Alert>{save.problem.errors ? Object.values(save.problem.errors).flat().join(' ') : save.problem.title}</Alert>}
      {chart.isError || data.isError ? <Alert>{problemOf(chart.error ?? data.error)}</Alert> : (
        <>
          <div className="stat-strip sm:grid-cols-2 xl:grid-cols-4">
            <Stat label="Balance in the books" value={r && figure(r.bookBalance)} />
            <Stat label="Less deposits not at the bank" value={r && money(pending('deposit') / 100)} />
            <Stat label="Add payments not at the bank" value={r && money(pending('withdrawal') / 100)} />
            <Stat label="Balance the bank should show" value={r && figure(bank / 100)} note={`On ${date(asOf)}`} />
          </div>
          <div className="filter-bar">
            <Field label="Closing balance on the bank statement"><Input type="number" inputMode="decimal" step="0.01" className="sm:w-56" value={statement} onChange={(e) => setStatement(e.target.value)} /></Field>
            <div className="min-w-0 flex-1" aria-live="polite">
              {difference === 0 && <Notice tone="good">This matches the statement.{changed > 0 && ' Save to keep the dates.'}</Notice>}
              {difference !== null && difference !== 0 && <Notice tone="warn">The statement is {money(Math.abs(difference) / 100)} {difference > 0 ? 'higher' : 'lower'}. Look for entries with a missing date, or bank charges and interest that need a voucher.</Notice>}
              {difference === null && <p className="pb-2 text-sm text-muted">Enter it to check that the books agree with the bank. It is not saved.</p>}
            </div>
          </div>
          <Card title={r ? count(r.entries.length, 'entry', 'entries') : 'Entries'}>
            <DataTable rows={r?.entries.map((e) => ({ ...e, id: keyOf(e) }))} loading={data.isLoading || chart.isLoading} empty="Everything up to this date has reached the bank."
              columns={[
                { header: 'Date', cell: (e) => date(e.date), className: 'whitespace-nowrap max-sm:hidden' },
                { header: 'Voucher', cell: (e) => {
                  const to = documentLink(e.sourceType, e.openId)
                  return <>{to ? <Link className="link" to={to}>{e.documentNo}</Link> : e.documentNo}<span className="block text-xs text-muted">{e.voucherType}</span><span className="block text-xs text-muted sm:hidden">{date(e.date)}</span><span className="block text-ink-2 whitespace-normal sm:hidden">{e.particulars}</span></>
                }, className: 'whitespace-nowrap max-sm:pl-5' },
                { header: 'Particulars', cell: (e) => <>{e.particulars}{e.narration && <span className="block text-xs text-muted">{e.narration}</span>}</>, className: 'min-w-40 max-sm:hidden' },
                { header: 'Deposit', cell: (e) => (e.deposit ? money(e.deposit) : ''), className: 'text-right' },
                { header: 'Payment', cell: (e) => (e.withdrawal ? money(e.withdrawal) : ''), className: 'text-right' },
                { header: 'Date at the bank', cell: (e) => manage ? (
                  <><span className="hidden print:inline">{value(e) && date(value(e))}</span><span className="flex items-center gap-1 print:hidden">
                    <Input type="date" className="w-38" aria-label={`Date ${e.documentNo} reached the bank`} max={today()} value={value(e)} onChange={(x) => set(e, x.target.value)} />
                    {!value(e) && <Button variant="ghost" className="px-2" aria-label={`Use ${date(e.date)} for ${e.documentNo}`} onClick={() => set(e, e.date)}>Same day</Button>}
                  </span></>
                ) : value(e) && date(value(e)) },
              ]} />
          </Card>
        </>
      )}
    </div>
  )
}
