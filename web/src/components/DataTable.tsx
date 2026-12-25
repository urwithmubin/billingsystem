import type { ReactNode } from 'react'
import { Alert, Button } from './ui'
import { Icon } from './Icon'

export type Column<T> = { header: string; cell: (row: T) => ReactNode; className?: string }

/** Clicks on a link, button or field inside a row belong to that control, not to the row. */
const ownControl = (e: { target: EventTarget }) => !!(e.target as HTMLElement).closest('a, button, input, select, textarea, label')

/**
 * Table used by list screens. Figures (columns with text-right) line up; the first column stays in view when a narrow
 * screen scrolls sideways; rows that open a record work from the keyboard too.
 */
export function DataTable<T extends { id: string }>({ rows, columns, loading, error, empty = 'Nothing here yet.', emptyAction, onRowClick }: {
  rows: T[] | undefined
  columns: Column<T>[]
  loading?: boolean
  error?: boolean
  empty?: string
  emptyAction?: ReactNode
  onRowClick?: (row: T) => void
}) {
  const look = (c: Column<T>, i: number) => `${i === 0 ? 'pl-5 max-sm:sticky max-sm:left-0 max-sm:z-[1]' : ''} ${i === columns.length - 1 ? 'pr-5' : ''} ${c.className?.includes('text-right') ? 'tabular-nums whitespace-nowrap' : ''} ${c.className ?? ''}`
  if (error && !rows) return <Alert>This list could not be loaded. Check your connection, then use Refresh at the top of the page.</Alert>
  return (
    <div className="relative -mx-5 overflow-x-auto first:-mt-5 last:-mb-5">
      <table className="w-full text-left text-sm">
        <thead className="table-head">
          <tr>{columns.map((c, i) => <th key={i} scope="col" className={`bg-sunken px-3 py-2.5 ${look(c, i)}`}>{c.header || <span className="sr-only">Actions</span>}</th>)}</tr>
        </thead>
        <tbody className="divide-y divide-rule">
          {rows?.map((row) => (
            <tr key={row.id} className={onRowClick ? 'group row-link' : ''} tabIndex={onRowClick ? 0 : undefined}
              onClick={onRowClick && ((e) => { if (!ownControl(e)) onRowClick(row) })}
              onKeyDown={onRowClick && ((e) => {
                if (e.key !== 'Enter' || e.target !== e.currentTarget) return
                e.preventDefault() // or the same key press would go on to click the button a dialog focuses as it opens
                onRowClick(row)
              })}>
              {columns.map((c, i) => <td key={i} className={`px-3 py-2.5 ${i === 0 ? 'max-sm:bg-surface' : ''} ${look(c, i)}`}>{c.cell(row)}</td>)}
            </tr>
          ))}
          {loading && !rows && Array.from({ length: 6 }, (_, r) => (
            <tr key={r} aria-hidden>{columns.map((c, i) => <td key={i} className={`px-3 py-3.5 ${look(c, i)}`}><span className={`skeleton h-4 ${i === 0 ? 'w-24' : 'w-3/4'}`} /></td>)}</tr>
          ))}
        </tbody>
      </table>
      {loading && !rows && <p role="status" className="sr-only">Loading…</p>}
      {rows?.length === 0 && (
        <div className="flex flex-col items-center gap-3 px-5 py-12 text-center text-sm text-muted">
          <Icon name="inbox" className="size-8 text-faint" />
          <p className="max-w-[48ch]">{empty}</p>
          {emptyAction}
        </div>
      )}
    </div>
  )
}

export function Pager({ page, pageSize, total, onPage }: { page: number; pageSize: number; total: number; onPage: (page: number) => void }) {
  const pages = Math.max(1, Math.ceil(total / pageSize))
  if (pages <= 1) return null
  const from = (page - 1) * pageSize + 1
  return (
    <nav aria-label="Pages" className="-mx-5 -mb-5 flex flex-wrap items-center justify-between gap-2 border-t border-rule px-5 py-3 text-sm">
      <span className="text-muted tabular-nums">{from} to {Math.min(total, page * pageSize)} of {total}</span>
      <span className="flex items-center gap-2">
        <Button type="button" variant="secondary" disabled={page <= 1} onClick={() => onPage(page - 1)}>Previous</Button>
        <span className="px-1 text-muted tabular-nums">Page {page} of {pages}</span>
        <Button type="button" variant="secondary" disabled={page >= pages} onClick={() => onPage(page + 1)}>Next</Button>
      </span>
    </nav>
  )
}
