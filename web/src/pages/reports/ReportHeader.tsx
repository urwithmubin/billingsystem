import type { ReactNode } from 'react'
import { Button, PageHeader } from '../../components/ui'
import { Letterhead } from '../../components/Letterhead'
import { SavedViews } from '../../components/SavedViews'
import { download } from './download'

/** Report title with CSV, Excel and print (save as PDF) actions. `path` is the API path with its filters, without `format`. */
export function ReportHeader({ title, subtitle, path, fileName, children }: { title: string; subtitle?: ReactNode; path?: string; fileName?: string; children?: ReactNode }) {
  const sep = path?.includes('?') ? '&' : '?'
  return (
    <div>
      <Letterhead />
      <PageHeader title={title} subtitle={subtitle} actions={<>
        {children}
        <SavedViews />
        {path && fileName && (
          <>
            <Button variant="secondary" icon="download" onClick={() => download(`${path}${sep}format=xlsx`, `${fileName}.xlsx`)}>Excel</Button>
            <Button variant="secondary" icon="download" onClick={() => download(`${path}${sep}format=csv`, `${fileName}.csv`)}>CSV</Button>
          </>
        )}
        <Button variant="secondary" icon="print" onClick={() => window.print()}>Print / PDF</Button>
      </>} />
    </div>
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
