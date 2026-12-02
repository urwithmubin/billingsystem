import type { ReactNode } from 'react'

export type Column<T> = { header: string; cell: (row: T) => ReactNode; className?: string }

/** Responsive table used by list screens: scrolls horizontally on small screens. */
export function DataTable<T extends { id: string }>({ rows, columns, loading, empty = 'Nothing here yet.', onRowClick }: {
  rows: T[] | undefined
  columns: Column<T>[]
  loading?: boolean
  empty?: string
  onRowClick?: (row: T) => void
}) {
  return (
    <div className="-m-5 overflow-x-auto">
      <table className="w-full text-left text-sm">
        <thead className="bg-slate-50 text-xs tracking-wide text-slate-500 uppercase">
          <tr>{columns.map((c) => <th key={c.header} className={`px-5 py-2.5 font-medium ${c.className ?? ''}`}>{c.header}</th>)}</tr>
        </thead>
        <tbody className="divide-y divide-slate-100">
          {rows?.map((row) => (
            <tr key={row.id} className={onRowClick ? 'cursor-pointer hover:bg-slate-50' : ''} onClick={() => onRowClick?.(row)}>
              {columns.map((c) => <td key={c.header} className={`px-5 py-3 ${c.className ?? ''}`}>{c.cell(row)}</td>)}
            </tr>
          ))}
          {rows?.length === 0 && <tr><td colSpan={columns.length} className="px-5 py-8 text-center text-slate-500">{empty}</td></tr>}
          {loading && <tr><td colSpan={columns.length} className="px-5 py-8 text-center text-slate-500">Loading…</td></tr>}
        </tbody>
      </table>
    </div>
  )
}

export function Pager({ page, pageSize, total, onPage }: { page: number; pageSize: number; total: number; onPage: (page: number) => void }) {
  const pages = Math.max(1, Math.ceil(total / pageSize))
  if (pages <= 1) return null
  return (
    <div className="mt-8 flex items-center justify-end gap-2 text-sm">
      <button className="rounded-md border border-slate-300 px-3 py-1.5 disabled:opacity-50" disabled={page <= 1} onClick={() => onPage(page - 1)}>Previous</button>
      <span className="text-slate-500">Page {page} of {pages}</span>
      <button className="rounded-md border border-slate-300 px-3 py-1.5 disabled:opacity-50" disabled={page >= pages} onClick={() => onPage(page + 1)}>Next</button>
    </div>
  )
}
