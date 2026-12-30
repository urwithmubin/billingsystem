import { Link } from 'react-router-dom'
import { date, money } from '../../lib/format'
import { useUrlFilters } from '../../components/ListFilters'
import { Alert, Card, Field, Input, Notice, PageState, Stat } from '../../components/ui'
import { ReportHeader } from '../reports/ReportHeader'
import { CompanyFilter, PeriodFilter, ProjectFilter, StatementTable } from './FinanceParts'
import { figure, ledgerLink, problemOf, queryOf, useFinance, useScope, type StatementRow, type StatementSection } from './financeTypes'

type ProfitLoss = {
  from: string; to: string; previousFrom: string; previousTo: string; directIncome: StatementSection; directExpenses: StatementSection; grossProfit: number; previousGrossProfit: number
  indirectIncome: StatementSection; indirectExpenses: StatementSection; netProfit: number; previousNetProfit: number
}
type BalanceSheet = { asOf: string; previousAsOf: string; yearStart: string; assets: StatementSection; liabilities: StatementSection; equity: StatementSection; openingDifference: number; difference: number }
type CashFlow = {
  from: string; to: string; opening: number; operating: StatementSection; investing: StatementSection; financing: StatementSection; netChange: number; closing: number; accounts: StatementRow[]
}

const strip = 'stat-strip sm:grid-cols-3'
const result = (v: number, what: string) => (v < 0 ? `${what} loss` : `${what} profit`)

export function ProfitLossPage() {
  const filters = useUrlFilters()
  const path = `/profit-loss?${queryOf(filters, ['from', 'to', 'companyId', 'projectId'])}`
  const data = useFinance<ProfitLoss>(path)
  const pl = data.data
  const scope = useScope(filters)
  return (
    <div className="space-y-6">
      <ReportHeader title="Profit and loss" subtitle="Income less costs for a period, beside the same dates a year before." path={`/finance${path}`} fileName="profit-and-loss" scope={scope} defaultFrom={pl?.from} endsToday />
      <div className="filter-bar">
        <PeriodFilter filters={filters} usual="This year so far" />
        <CompanyFilter filters={filters} />
        <ProjectFilter filters={filters} />
      </div>
      {!pl ? <PageState error={data.isError && problemOf(data.error)} /> : (
        <>
          <div className={`${strip} print:hidden`}>
            <Stat label="Income from operations" value={figure(pl.directIncome.amount)} note={`${figure(pl.directIncome.previous)} a year before`} />
            <Stat label={result(pl.grossProfit, 'Gross')} value={figure(pl.grossProfit)} note={`${figure(pl.previousGrossProfit)} a year before`} />
            <Stat label={result(pl.netProfit, 'Net')} value={figure(pl.netProfit)} note={`${figure(pl.previousNetProfit)} a year before`} tone={pl.netProfit < 0 ? 'bad' : undefined} />
          </div>
          <Card title={<span className="print:hidden">{date(pl.from)} to {date(pl.to)}</span>}>
            <StatementTable columns={['This period', 'Year before']}
              link={(id) => ledgerLink(id, { from: pl.from, to: pl.to, companyId: filters.get('companyId'), projectId: filters.get('projectId') })}
              blocks={[pl.directIncome, pl.directExpenses, { total: result(pl.grossProfit, 'Gross'), amount: pl.grossProfit, previous: pl.previousGrossProfit },
                pl.indirectIncome, pl.indirectExpenses, { total: result(pl.netProfit, 'Net'), amount: pl.netProfit, previous: pl.previousNetProfit }]} />
          </Card>
        </>
      )}
    </div>
  )
}

export function BalanceSheetPage() {
  const filters = useUrlFilters()
  const query = queryOf(filters, ['companyId'])
  if (filters.get('to')) query.set('asOf', filters.get('to'))
  const path = `/balance-sheet?${query}`
  const data = useFinance<BalanceSheet>(path)
  const bs = data.data
  const scope = useScope(filters)
  const link = (id: string) => ledgerLink(id, { from: bs!.yearStart, to: bs!.asOf, companyId: filters.get('companyId') })
  const columns: [string, string] = bs ? [date(bs.asOf), date(bs.previousAsOf)] : ['', '']
  return (
    <div className="space-y-6">
      <ReportHeader title="Balance sheet" subtitle="What the business owns and owes on a day, beside the end of the year before." path={`/finance${path}`} fileName="balance-sheet" scope={scope} endsToday />
      <div className="filter-bar">
        <Field label="As of"><Input type="date" value={filters.get('to')} onChange={(e) => filters.set('to', e.target.value)} /></Field>
        <CompanyFilter filters={filters} />
      </div>
      {!bs ? <PageState error={data.isError && problemOf(data.error)} /> : (
        <>
          {bs.difference !== 0 && <Alert>Assets differ from liabilities and equity by {money(Math.abs(bs.difference))}. This should never happen: please report it with the date you picked.</Alert>}
          {bs.openingDifference !== 0 && (
            <Notice tone="warn">
              Opening balances are {money(Math.abs(bs.openingDifference))} out, shown in equity as “Opening balance difference”. It clears when an{' '}
              <Link className="font-medium underline underline-offset-2" to="/finance/vouchers/new?type=5">opening balance voucher</Link> says where the opening stock and other balances came from.
            </Notice>
          )}
          <div className={`${strip} print:hidden`}>
            <Stat label="Assets" value={figure(bs.assets.amount)} note={`${figure(bs.assets.previous)} on ${date(bs.previousAsOf)}`} />
            <Stat label="Liabilities" value={figure(bs.liabilities.amount)} note={`${figure(bs.liabilities.previous)} on ${date(bs.previousAsOf)}`} />
            <Stat label="Equity" value={figure(bs.equity.amount)} note={`${figure(bs.equity.previous)} on ${date(bs.previousAsOf)}`} tone={bs.equity.amount < 0 ? 'bad' : undefined} />
          </div>
          <div className="grid gap-6 xl:grid-cols-2 xl:items-start print:block">
            <Card title="What the business owns"><StatementTable columns={columns} link={link} blocks={[bs.assets]} /></Card>
            <Card title="How it is funded">
              <StatementTable columns={columns} link={link} blocks={[bs.equity, bs.liabilities,
                { total: 'Total equity and liabilities', amount: bs.equity.amount + bs.liabilities.amount, previous: bs.equity.previous + bs.liabilities.previous }]} />
            </Card>
          </div>
        </>
      )}
    </div>
  )
}

export function CashFlowPage() {
  const filters = useUrlFilters()
  const path = `/cash-flow?${queryOf(filters, ['from', 'to', 'companyId'])}`
  const data = useFinance<CashFlow>(path)
  const cf = data.data
  const scope = useScope(filters)
  const link = (id: string) => ledgerLink(id, { from: cf!.from, to: cf!.to, companyId: filters.get('companyId') })
  return (
    <div className="space-y-6">
      <ReportHeader title="Cash flow" subtitle="Where money in cash and bank came from and went. Transfers between your own accounts are left out." path={`/finance${path}`} fileName="cash-flow" scope={scope} defaultFrom={cf?.from} endsToday />
      <div className="filter-bar">
        <PeriodFilter filters={filters} usual="This year so far" />
        <CompanyFilter filters={filters} />
      </div>
      {!cf ? <PageState error={data.isError && problemOf(data.error)} /> : (
        <>
          <div className={`${strip} print:hidden`}>
            <Stat label="Opening cash and bank" value={figure(cf.opening)} note={date(cf.from)} />
            <Stat label="Net change" value={figure(cf.netChange)} />
            <Stat label="Closing cash and bank" value={figure(cf.closing)} note={date(cf.to)} tone={cf.closing < 0 ? 'bad' : undefined} />
          </div>
          <div className="grid gap-6 xl:grid-cols-[minmax(0,3fr)_minmax(0,2fr)] xl:items-start print:block">
            <Card title="Movement">
              <StatementTable columns={['Received (paid)']} link={link} blocks={[{ total: 'Opening cash and bank', amount: cf.opening, previous: 0 }, cf.operating, cf.investing, cf.financing,
                { total: 'Net change', amount: cf.netChange, previous: 0 }, { total: 'Closing cash and bank', amount: cf.closing, previous: 0 }]} />
            </Card>
            <Card title="Balances">
              <StatementTable columns={[date(cf.to), date(cf.from)]} link={link}
                blocks={[{ key: 'accounts', title: 'Cash and bank accounts', rows: cf.accounts, amount: cf.closing, previous: cf.opening }]} />
            </Card>
          </div>
        </>
      )}
    </div>
  )
}
