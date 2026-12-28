import { Fragment } from 'react'
import { Link } from 'react-router-dom'
import { date, money } from '../../lib/format'
import { useUrlFilters } from '../../components/ListFilters'
import { Alert, Card, Notice } from '../../components/ui'
import { ReportHeader } from '../reports/ReportHeader'
import { CompanyFilter, PeriodFilter, ReportTable, SkeletonRows } from './FinanceParts'
import { ledgerLink, natures, problemOf, queryOf, useFinance, useScope, type Nature } from './financeTypes'

type Figures = { openingDebit: number; openingCredit: number; debit: number; credit: number; closingDebit: number; closingCredit: number }
type Row = Figures & { id: string | null; code: string | null; name: string; group: string; nature: Nature }
type TrialBalance = Figures & { from: string; to: string; yearStart: string; rows: Row[] }

const columns: [keyof Figures, string, string][] = [
  ['openingDebit', 'Opening debit', 'hidden lg:table-cell'], ['openingCredit', 'Opening credit', 'hidden lg:table-cell'],
  ['debit', 'Debit', 'hidden md:table-cell'], ['credit', 'Credit', 'hidden md:table-cell'], ['closingDebit', 'Closing debit', ''], ['closingCredit', 'Closing credit', 'pr-5'],
]

/** Opening balance, movement and closing balance of every account, and the proof that debits equal credits. */
export function TrialBalancePage() {
  const filters = useUrlFilters()
  const path = `/trial-balance?${queryOf(filters, ['from', 'to', 'companyId'])}`
  const data = useFinance<TrialBalance>(path)
  const tb = data.data
  const scope = useScope(filters)
  const balanced = tb && tb.closingDebit === tb.closingCredit && tb.debit === tb.credit && tb.openingDebit === tb.openingCredit
  const figures = (f: Figures, blank: boolean) => columns.map(([key, , look]) => <td key={key} className={`px-3 py-2 text-right whitespace-nowrap tabular-nums ${look}`}>{blank && f[key] === 0 ? '' : money(f[key])}</td>)

  return (
    <div className="space-y-6">
      <ReportHeader title="Trial balance" subtitle="Income and expense accounts start each financial year at zero. Open an account to see its entries." path={`/finance${path}`} fileName="trial-balance" scope={scope} defaultFrom={tb?.from} endsToday />
      <div className="filter-bar">
        <PeriodFilter filters={filters} usual="This year so far" />
        <CompanyFilter filters={filters} />
      </div>
      {tb && !balanced && <Alert>Debits and credits differ. This should never happen: please report it with the period you picked.</Alert>}
      {data.isError ? <Alert>{problemOf(data.error)}</Alert> : (
        <Card title={tb ? <span className="print:hidden">{date(tb.from)} to {date(tb.to)}</span> : 'Accounts'}>
          <ReportTable className="grouped" head={
            <tr>
              <th scope="col" className="py-2.5 pr-3 pl-5">Account</th>
              {columns.map(([key, label, look]) => <th key={key} scope="col" className={`px-3 py-2.5 text-right ${look}`}>{label}</th>)}
            </tr>
          }>
            {data.isLoading && <SkeletonRows columns={7} rows={12} />}
            {tb && tb.rows.length > 0 && (
              <tbody className="divide-y divide-rule">
                {([1, 2, 3, 4, 5] as Nature[]).map((n) => {
                  const rows = tb.rows.filter((r) => r.nature === n)
                  return rows.length > 0 && (
                    <Fragment key={n}>
                      <tr><th scope="colgroup" colSpan={7} className="bg-sunken py-2 pr-3 pl-5 text-left font-semibold text-ink">{natures[n]}</th></tr>
                      {rows.map((r) => (
                        <tr key={r.id ?? r.name}>
                          <td className="py-2 pr-3 pl-5">{r.id ? <Link className="link" to={ledgerLink(r.id, { from: tb.from, to: tb.to, companyId: filters.get('companyId') })}>{r.name}</Link> : r.name}<span className="ml-2 text-xs text-muted max-sm:hidden">{r.code}</span></td>
                          {figures(r, true)}
                        </tr>
                      ))}
                    </Fragment>
                  )
                })}
                <tr className="bg-accent-50 font-semibold text-ink"><th scope="row" className="py-2.5 pr-3 pl-5 text-left">Total</th>{figures(tb, false)}</tr>
              </tbody>
            )}
          </ReportTable>
          {tb?.rows.length === 0 && <p className="py-10 text-center text-sm text-muted">There are no entries up to this date.</p>}
        </Card>
      )}
      {tb && balanced && tb.rows.length > 0 && <Notice tone="good">Debits equal credits.</Notice>}
    </div>
  )
}
