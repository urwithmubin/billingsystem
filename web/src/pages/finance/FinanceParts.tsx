import type { ReactNode } from 'react'
import { Link } from 'react-router-dom'
import { useList } from '../../lib/options'
import { today } from '../../lib/format'
import { Field, Input, Select, cx } from '../../components/ui'
import { figure, type Account, type ChartOfAccounts, type Filters, type StatementRow, type StatementSection } from './financeTypes'

const iso = (y: number, m: number, d: number) => `${new Date(y, m, d).toLocaleDateString('en-CA')}`

function periods(): Record<string, { label: string; from: string; to: string }> {
  const [y, m] = [Number(today().slice(0, 4)), Number(today().slice(5, 7)) - 1]
  const quarter = m - (m % 3)
  return {
    month: { label: 'This month', from: iso(y, m, 1), to: iso(y, m + 1, 0) },
    'last-month': { label: 'Last month', from: iso(y, m - 1, 1), to: iso(y, m, 0) },
    quarter: { label: 'This quarter', from: iso(y, quarter, 1), to: iso(y, quarter + 3, 0) },
    'last-quarter': { label: 'Last quarter', from: iso(y, quarter - 3, 1), to: iso(y, quarter, 0) },
  }
}

/** Period, From and To. Blank dates mean the report's own default, which `usual` names. */
export function PeriodFilter({ filters, usual }: { filters: Filters; usual: string }) {
  const all = periods()
  const [from, to] = [filters.get('from'), filters.get('to')]
  const current = !from && !to ? '' : Object.keys(all).find((k) => all[k].from === from && all[k].to === to) ?? 'custom'
  return (
    <>
      <Field label="Period">
        <Select className="sm:w-44" value={current} onChange={(e) => filters.setAll({ from: all[e.target.value]?.from ?? '', to: all[e.target.value]?.to ?? '' })}>
          <option value="">{usual}</option>
          {Object.entries(all).map(([k, p]) => <option key={k} value={k}>{p.label}</option>)}
          {current === 'custom' && <option value="custom">Chosen dates</option>}
        </Select>
      </Field>
      <Field label="From"><Input type="date" value={from} onChange={(e) => filters.set('from', e.target.value)} /></Field>
      <Field label="To"><Input type="date" value={to} onChange={(e) => filters.set('to', e.target.value)} /></Field>
    </>
  )
}

/** Hidden for a business with one company, where it would change nothing. */
export function CompanyFilter({ filters }: { filters: Filters }) {
  const companies = useList('/companies')
  if (companies.length < 2) return null
  return (
    <Field label="Company">
      <Select className="sm:w-56" value={filters.get('companyId')} onChange={(e) => filters.set('companyId', e.target.value)}>
        <option value="">All companies</option>
        {companies.map((c) => <option key={c.id} value={c.id}>{c.legalName}</option>)}
      </Select>
    </Field>
  )
}

export function ProjectFilter({ filters }: { filters: Filters }) {
  const projects = useList('/projects')
  if (projects.length === 0) return null
  return (
    <Field label="Project">
      <Select className="sm:w-56" value={filters.get('projectId')} onChange={(e) => filters.set('projectId', e.target.value)}>
        <option value="">All projects</option>
        {projects.map((p) => <option key={p.id} value={p.id}>{p.code} · {p.name}</option>)}
      </Select>
    </Field>
  )
}

/** Accounts for a picker, under their groups in the order of the chart. */
export function AccountOptions({ chart, include }: { chart: ChartOfAccounts | undefined; include?: (a: Account) => boolean }) {
  return chart?.groups.map((g) => {
    const own = chart.accounts.filter((a) => a.groupId === g.id && (include ? include(a) : a.status === 1))
    return own.length > 0 && <optgroup key={g.id} label={g.name}>{own.map((a) => <option key={a.id} value={a.id}>{a.code} · {a.name}</option>)}</optgroup>
  })
}

/** Frame and look of the tables on the finance pages that are not plain lists. */
export function ReportTable({ head, children, className }: { head: ReactNode; children: ReactNode; className?: string }) {
  return (
    <div className="relative -mx-5 overflow-x-auto first:-mt-5 last:-mb-5">
      <table className={cx('w-full text-left text-sm', className)}>
        <thead className="table-head">{head}</thead>
        {children}
      </table>
    </div>
  )
}

export function SkeletonRows({ columns, rows = 8 }: { columns: number; rows?: number }) {
  return (
    <tbody aria-hidden>
      {Array.from({ length: rows }, (_, r) => (
        <tr key={r}>{Array.from({ length: columns }, (_, i) => <td key={i} className={cx('px-3 py-3', i === 0 && 'pl-5', i === columns - 1 && 'pr-5')}><span className={cx('skeleton h-4', i === 0 ? 'w-40 max-w-full' : 'ml-auto w-16')} /></td>)}</tr>
      ))}
    </tbody>
  )
}

export type StatementBlock = StatementSection | { total: string; amount: number; previous: number }

const indents = ['', 'pl-4', 'pl-8', 'pl-12', 'pl-16']

/** The name in a grouped table, set in by its depth. The space sits inside the cell so that print keeps it. */
export const Indented = ({ depth, children }: { depth: number; children: ReactNode }) => <div className={indents[Math.min(depth, indents.length - 1)]}>{children}</div>

/**
 * The body of a profit and loss account, balance sheet or cash flow: sections with their groups and accounts, a total for each,
 * and results such as the gross profit between them. Accounts open their ledger.
 */
export function StatementTable({ blocks, columns, link }: { blocks: StatementBlock[]; columns: [string] | [string, string]; link: (accountId: string) => string }) {
  const second = columns.length === 2
  const cells = (r: { amount: number; previous: number }, look = '') => (
    <>
      <td className={cx('px-3 py-2 text-right whitespace-nowrap tabular-nums', !second && 'pr-5', look)}>{figure(r.amount)}</td>
      {second && <td className={cx('py-2 pr-5 pl-3 text-right whitespace-nowrap text-muted tabular-nums', look)}>{figure(r.previous)}</td>}
    </>
  )
  const name = (r: StatementRow) => (r.accountId ? <Link className="text-ink-2 underline-offset-2 hover:text-accent-700 hover:underline" to={link(r.accountId)}>{r.name}</Link> : r.name)
  return (
    <ReportTable className="grouped" head={
      <tr>
        <th scope="col" className="py-2.5 pr-3 pl-5">Particulars</th>
        <th scope="col" className={cx('px-3 py-2.5 text-right', !second && 'pr-5')}>{columns[0]}</th>
        {second && <th scope="col" className="py-2.5 pr-5 pl-3 text-right">{columns[1]}</th>}
      </tr>
    }>
      {blocks.map((b) => 'total' in b
        ? (
          <tbody key={b.total}>
            <tr className="border-y border-rule-strong bg-accent-50 font-semibold text-ink"><th scope="row" className="py-2.5 pr-3 pl-5 text-left">{b.total}</th>{cells(b, 'text-ink')}</tr>
          </tbody>
        )
        : (
          <tbody key={b.key} className="divide-y divide-rule">
            <tr><th scope="colgroup" colSpan={columns.length + 1} className="bg-sunken py-2 pr-3 pl-5 text-left font-semibold text-ink">{b.title}</th></tr>
            {b.rows.map((r, i) => (
              <tr key={r.accountId ?? `${r.name}${i}`} className={r.kind === 'group' ? 'font-medium text-ink' : ''}>
                <td className="py-2 pr-3 pl-5"><Indented depth={r.depth}>{name(r)}</Indented></td>
                {cells(r)}
              </tr>
            ))}
            {b.rows.length === 0 && <tr><td colSpan={columns.length + 1} className="px-5 py-2 text-muted">Nothing here.</td></tr>}
            <tr className="font-semibold text-ink"><th scope="row" className="py-2 pr-3 pl-5 text-left">Total {b.title.toLowerCase()}</th>{cells(b)}</tr>
          </tbody>
        ))}
    </ReportTable>
  )
}
