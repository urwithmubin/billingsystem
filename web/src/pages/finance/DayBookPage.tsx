import { useState } from 'react'
import { Link } from 'react-router-dom'
import { count, date, money, today } from '../../lib/format'
import { useUrlFilters } from '../../components/ListFilters'
import { Pager } from '../../components/DataTable'
import { Icon } from '../../components/Icon'
import { Alert, Button, Card, Field, IconButton, Input, Select, cx } from '../../components/ui'
import { ReportHeader, Totals } from '../reports/ReportHeader'
import { CompanyFilter, Indented, ReportTable, SkeletonRows } from './FinanceParts'
import { documentLink, entryTypes, problemOf, queryOf, useFinance, useScope } from './financeTypes'

type Entry = {
  sourceType: string; sourceId: string; openId: string; date: string; voucherType: string; documentNo: string; narration: string | null; amount: number
  lines: { accountId: string; account: string; party: string | null; debit: number; credit: number }[]
}
type DayBook = { from: string; to: string; entries: Entry[]; page: number; pageSize: number; total: number; debit: number; credit: number }

/** Every entry of a day or period with its debits and credits, whatever document it came from. */
export function DayBookPage() {
  const [page, setPage] = useState(1)
  const filters = useUrlFilters(() => setPage(1))
  const query = queryOf(filters, ['companyId', 'type'])
  const from = filters.get('from') || filters.get('to') || today()
  const to = filters.get('to') || from
  query.set('from', from)
  query.set('to', to)
  const path = `/day-book?${query}`
  const data = useFinance<DayBook>(`${path}&page=${page}`)
  const book = data.data
  const pages = book ? Math.ceil(book.total / book.pageSize) : 1
  const scope = [useScope(filters), filters.get('type') && `${filters.get('type')} entries only`, pages > 1 && `Page ${page} of ${pages}`].filter(Boolean).join('. ')
  const move = (days: number) => {
    const d = new Date(`${from}T00:00:00`)
    d.setDate(d.getDate() + days)
    const day = d.toLocaleDateString('en-CA')
    filters.setAll({ from: day, to: day })
  }

  return (
    <div className="space-y-6">
      <ReportHeader title="Day book" subtitle="Every entry in the books in date order: invoices, bills, receipts, payments, stock and vouchers." path={`/finance${path}`} fileName="day-book" scope={scope} defaultFrom={from} endsToday />
      <div className="filter-bar">
        <Field label="From"><Input type="date" value={from} onChange={(e) => filters.setAll({ from: e.target.value, to: e.target.value > to ? e.target.value : to })} /></Field>
        <Field label="To"><Input type="date" value={to} onChange={(e) => filters.setAll({ from, to: e.target.value })} /></Field>
        <div className="flex items-center gap-1">
          <IconButton icon="back" label="Day before" onClick={() => move(-1)} />
          <Button variant="secondary" onClick={() => filters.setAll({ from: '', to: '' })}>Today</Button>
          <IconButton icon="back" label="Day after" className="[&_svg]:rotate-180" onClick={() => move(1)} />
        </div>
        <Field label="Entries">
          <Select className="sm:w-44" value={filters.get('type')} onChange={(e) => filters.set('type', e.target.value)}>
            <option value="">All entries</option>
            {entryTypes.map((t) => <option key={t}>{t}</option>)}
          </Select>
        </Field>
        <CompanyFilter filters={filters} />
      </div>

      {data.isError ? <Alert>{problemOf(data.error)}</Alert> : (
        <Card title={book ? count(book.total, 'entry', 'entries') : 'Entries'}>
          <ReportTable className="day-book grouped" head={
            <tr>
              <th scope="col" className="hidden py-2.5 pr-3 pl-5 sm:table-cell">Date</th>
              <th scope="col" className="px-3 py-2.5 max-sm:pl-5">Voucher</th>
              <th scope="col" className="w-full px-3 py-2.5">Account</th>
              <th scope="col" className="px-3 py-2.5 text-right">Debit</th>
              <th scope="col" className="py-2.5 pr-5 pl-3 text-right">Credit</th>
            </tr>
          }>
            {data.isLoading && <SkeletonRows columns={5} />}
            {book?.entries.map((e) => {
              const to = documentLink(e.sourceType, e.openId)
              const rows = e.lines.length + (e.narration ? 1 : 0)
              return (
                <tbody key={`${e.sourceType}${e.sourceId}${e.date}`} className="border-b border-rule align-top last:border-0">
                  {e.lines.map((l, i) => (
                    <tr key={i}>
                      {i === 0 && (
                        <>
                          <td rowSpan={rows} className="hidden py-2.5 pr-3 pl-5 whitespace-nowrap sm:table-cell">{date(e.date)}</td>
                          <td rowSpan={rows} className="px-3 py-2.5 whitespace-nowrap max-sm:pl-5">
                            {to ? <Link className="link" to={to}>{e.documentNo}</Link> : e.documentNo}
                            <span className="block text-xs text-muted">{e.voucherType}</span>
                            <span className="block text-xs text-muted sm:hidden">{date(e.date)}</span>
                          </td>
                        </>
                      )}
                      <td className={cx('min-w-40 px-3', i === 0 ? 'pt-2.5 pb-1' : 'py-1')}><Indented depth={l.credit > 0 ? 1 : 0}>{l.account}{l.party && <span className="text-muted">, {l.party}</span>}</Indented></td>
                      <td className={cx('px-3 text-right whitespace-nowrap tabular-nums', i === 0 ? 'pt-2.5 pb-1' : 'py-1')}>{l.debit ? money(l.debit) : ''}</td>
                      <td className={cx('pr-5 pl-3 text-right whitespace-nowrap tabular-nums', i === 0 ? 'pt-2.5 pb-1' : 'py-1')}>{l.credit ? money(l.credit) : ''}</td>
                    </tr>
                  ))}
                  {e.narration && <tr><td colSpan={3} className="px-3 pt-0.5 pb-2.5 text-xs text-muted">{e.narration}</td></tr>}
                </tbody>
              )
            })}
          </ReportTable>
          {book?.entries.length === 0 && (
            <div className="flex flex-col items-center gap-3 px-5 py-12 text-center text-sm text-muted">
              <Icon name="inbox" className="size-8 text-faint" />
              <p className="max-w-[48ch]">{from === to ? `Nothing was posted on ${date(from)}.` : 'Nothing was posted in this period.'}</p>
            </div>
          )}
          {book && book.entries.length > 0 && <Totals cells={[['Entries', book.total], ['Total debit', money(book.debit)], ['Total credit', money(book.credit)]]} />}
          {book && pages > 1 && <div className="mt-5 print:hidden"><Pager page={page} pageSize={book.pageSize} total={book.total} onPage={setPage} /></div>}
        </Card>
      )}
    </div>
  )
}
