import type { ReactNode } from 'react'
import { Button, PageHeader } from '../../components/ui'
import { useUrlFilters } from '../../components/ListFilters'
import { date, today } from '../../lib/format'
import { ReportPrintHead } from '../../print/PrintSheet'
import { SavedViews } from '../../components/SavedViews'
import { download } from './download'

type ReportHeaderProps = {
  title: string
  subtitle?: ReactNode
  /** The API path with its filters, without `format`. */
  path?: string
  fileName?: string
  /** The other filters in force, in words, so that a filtered print is not taken for the full report. */
  scope?: string
  /** Where the period starts when the From date is blank. */
  defaultFrom?: string
  /** The report stops at today when the To date is blank. */
  endsToday?: boolean
  /** The page prints a sheet of its own; false while there is nothing to print. */
  ownSheet?: boolean
  children?: ReactNode
}

/** Report title with CSV, Excel and print (save as PDF) actions, and the letterhead and title of the printed report. */
export function ReportHeader({ title, subtitle, path, fileName, scope, defaultFrom, endsToday, ownSheet, children }: ReportHeaderProps) {
  const filters = useUrlFilters()
  const from = filters.get('from') || defaultFrom
  const to = filters.get('to')
  const until = to || (endsToday ? today() : '')
  const period = from ? (until ? `${date(from)} to ${date(until)}` : `From ${date(from)}`) : until ? `Up to ${date(until)}` : 'All dates'
  const sep = path?.includes('?') ? '&' : '?'
  return (
    <>
      {ownSheet === undefined && <ReportPrintHead title={title} period={period} scope={scope} />}
      <div className="print:hidden">
        <PageHeader title={title} subtitle={subtitle} actions={<>
          {children}
          <SavedViews />
          {path && fileName && (
            <>
              <Button variant="secondary" icon="download" onClick={() => download(`${path}${sep}format=xlsx`, `${fileName}.xlsx`)}>Excel</Button>
              <Button variant="secondary" icon="download" onClick={() => download(`${path}${sep}format=csv`, `${fileName}.csv`)}>CSV</Button>
            </>
          )}
          {ownSheet !== false && <Button variant="secondary" icon="print" onClick={() => window.print()}>Print / PDF</Button>}
        </>} />
      </div>
    </>
  )
}

export function Totals({ cells, bare }: { cells: [string, number | string][]; bare?: boolean }) {
  return (
    <dl className={`flex flex-wrap gap-x-10 gap-y-3 text-sm ${bare ? '' : '-mx-5 mt-5 -mb-5 rounded-b-card border-t border-rule bg-sunken px-5 py-3.5'}`}>
      {cells.map(([label, value]) => (
        <div key={label}>
          <dt className="text-xs text-muted">{label}</dt>
          <dd className="font-semibold tabular-nums text-ink">{value}</dd>
        </div>
      ))}
    </dl>
  )
}
