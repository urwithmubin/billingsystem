import type { ReactNode } from 'react'
import { Button } from '../../components/ui'
import { SavedViews } from '../../components/SavedViews'
import { download } from './download'

/** Report title with CSV, Excel and print (save as PDF) actions. `path` is the API path with its filters, without `format`. */
export function ReportHeader({ title, subtitle, path, fileName, children }: { title: string; subtitle?: ReactNode; path?: string; fileName?: string; children?: ReactNode }) {
  const sep = path?.includes('?') ? '&' : '?'
  return (
    <div className="flex flex-wrap items-start justify-between gap-3">
      <div>
        <h1 className="text-2xl font-semibold text-slate-900">{title}</h1>
        {subtitle && <p className="mt-1 text-sm text-slate-500">{subtitle}</p>}
      </div>
      <div className="flex flex-wrap gap-2 print:hidden">
        {children}
        <SavedViews />
        {path && fileName && (
          <>
            <Button variant="secondary" onClick={() => download(`${path}${sep}format=xlsx`, `${fileName}.xlsx`)}>Excel</Button>
            <Button variant="secondary" onClick={() => download(`${path}${sep}format=csv`, `${fileName}.csv`)}>CSV</Button>
          </>
        )}
        <Button variant="secondary" onClick={() => window.print()}>Print / PDF</Button>
      </div>
    </div>
  )
}

export function Totals({ cells, bare }: { cells: [string, number | string][]; bare?: boolean }) {
  return (
    <dl className={`flex flex-wrap gap-x-8 gap-y-2 text-sm ${bare ? '' : 'mt-4 border-t border-slate-100 pt-3'}`}>
      {cells.map(([label, value]) => (
        <div key={label}>
          <dt className="text-xs tracking-wide text-slate-500 uppercase">{label}</dt>
          <dd className="font-semibold tabular-nums text-slate-900">{value}</dd>
        </div>
      ))}
    </dl>
  )
}
