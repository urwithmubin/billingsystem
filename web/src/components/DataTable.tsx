import { useRef, type KeyboardEvent, type PointerEvent, type ReactNode } from 'react'
import { Alert, Button, cx } from './ui'
import { Icon } from './Icon'

export type Column<T> = {
  header: string
  cell: (row: T) => ReactNode
  className?: string
  /** Names the column where the user can sort by it, hide it or change its width. */
  key?: string
  sortable?: boolean
  /** Identifies the row: stays in view on a phone and cannot be hidden. The first column when none is marked. */
  main?: boolean
}

export type Sort = { key: string; desc: boolean }

/** Clicks on a link, button or field inside a row belong to that control, not to the row. */
const ownControl = (e: { target: EventTarget }) => !!(e.target as HTMLElement).closest('a, button, input, select, textarea, label')

const minWidth = 72

/** The edge of a column heading: drag it, or focus it and use the arrow keys. */
function ResizeHandle({ label, width, onWidth }: { label: string; width?: number; onWidth: (width: number, from: HTMLElement) => void }) {
  const start = useRef<{ x: number; width: number } | null>(null)
  const cell = (e: { currentTarget: HTMLElement }) => e.currentTarget.closest('th')!
  return (
    <span role="separator" aria-orientation="vertical" aria-label={`Width of ${label}`} aria-valuenow={width} aria-valuemin={minWidth} tabIndex={0}
      className="absolute inset-y-0 right-0 w-2 cursor-col-resize touch-none border-r border-rule transition-colors hover:border-accent-600 focus-visible:border-accent-600 max-sm:hidden"
      onPointerDown={(e: PointerEvent<HTMLElement>) => {
        e.preventDefault()
        e.currentTarget.setPointerCapture(e.pointerId)
        start.current = { x: e.clientX, width: cell(e).offsetWidth }
      }}
      onPointerMove={(e: PointerEvent<HTMLElement>) => { if (start.current) onWidth(Math.max(minWidth, start.current.width + e.clientX - start.current.x), cell(e)) }}
      onPointerUp={() => { start.current = null }}
      onPointerCancel={() => { start.current = null }}
      onKeyDown={(e: KeyboardEvent<HTMLElement>) => {
        const step = e.key === 'ArrowRight' ? 16 : e.key === 'ArrowLeft' ? -16 : 0
        if (!step) return
        e.preventDefault()
        onWidth(Math.max(minWidth, cell(e).offsetWidth + step), cell(e))
      }} />
  )
}

/**
 * Table used by list screens. Figures (columns with text-right) line up; the main column stays in view when a narrow
 * screen scrolls sideways; rows that open a record work from the keyboard too. Sorting, picking rows and column widths
 * are there when the list passes them.
 */
export function DataTable<T extends { id: string }>({ rows, columns, loading, error, empty = 'Nothing here yet.', emptyAction, onRowClick, sort, onSort, selected, onSelected, rowLabel, widths, onWidths }: {
  rows: T[] | undefined
  columns: Column<T>[]
  loading?: boolean
  error?: boolean
  empty?: string
  emptyAction?: ReactNode
  onRowClick?: (row: T) => void
  sort?: Sort
  onSort?: (sort: Sort) => void
  selected?: ReadonlySet<string>
  onSelected?: (ids: Set<string>) => void
  /** Names a row for its checkbox. */
  rowLabel?: (row: T) => string
  /** Column widths by key. Set by the user; without any, the browser fits the columns. */
  widths?: Record<string, number>
  onWidths?: (widths: Record<string, number>) => void
}) {
  const main = Math.max(0, columns.findIndex((c) => c.main))
  const pick = !!selected && !!onSelected
  const sized = !!widths && Object.keys(widths).length > 0
  const look = (c: Column<T>, i: number) => cx(i === 0 && !pick && 'pl-5', i === main && (pick ? 'max-sm:sticky max-sm:left-11 max-sm:z-[1]' : 'max-sm:sticky max-sm:left-0 max-sm:z-[1]'),
    i === columns.length - 1 && 'pr-5', sized && 'truncate', c.className?.includes('text-right') && 'tabular-nums whitespace-nowrap', c.className)
  if (error && !rows) return <Alert>This list could not be loaded. Check your connection, then use Refresh at the top of the page.</Alert>
  const all = !!rows?.length && rows.every((r) => selected?.has(r.id))
  const toggle = (ids: string[], on: boolean) => {
    const next = new Set(selected)
    for (const id of ids) if (on) next.add(id)
    else next.delete(id)
    onSelected?.(next)
  }
  // The first change fixes every column at the width it has now, so that only the dragged one moves.
  const resize = (key: string, width: number, from: HTMLElement) => {
    const now = sized ? { ...widths } : {}
    if (!sized) for (const th of from.parentElement!.querySelectorAll<HTMLElement>('th[data-key]')) if (th.offsetWidth) now[th.dataset.key!] = th.offsetWidth
    onWidths?.({ ...now, [key]: Math.round(width) })
  }
  const last = columns.length - 1
  const total = sized ? columns.reduce((s, c) => s + (widths[c.key ?? ''] ?? 140), pick ? 44 : 0) : 0
  const pickCell = 'w-11 min-w-11 py-0 pl-5 max-sm:sticky max-sm:left-0 max-sm:z-[1]'
  return (
    <div className="relative -mx-5 overflow-x-auto first:-mt-5 last:-mb-5">
      <table className={cx('w-full text-left text-sm', sized && 'table-fixed')} style={sized ? { minWidth: total } : undefined}>
        <thead className="table-head">
          <tr>
            {pick && (
              <th scope="col" className={cx('bg-sunken', pickCell)}>
                <label className="-my-1 -ml-5 grid size-11 place-items-center"><input type="checkbox" aria-label="Pick all on this page" disabled={!rows?.length} checked={all}
                  ref={(el) => { if (el) el.indeterminate = !all && !!rows?.some((r) => selected.has(r.id)) }}
                  onChange={(e) => toggle(rows!.map((r) => r.id), e.target.checked)} /></label>
              </th>
            )}
            {columns.map((c, i) => {
              const sorted = !!c.sortable && sort?.key === c.key
              const right = c.className?.includes('text-right')
              return (
                <th key={c.key ?? i} data-key={c.key} scope="col" aria-sort={sorted ? (sort!.desc ? 'descending' : 'ascending') : undefined}
                  style={sized && i !== last ? { width: widths[c.key ?? ''] ?? 140 } : undefined}
                  className={cx('bg-sunken px-3 py-2.5', look(c, i), onWidths && !(i === main && pick) && 'relative', onWidths && 'sm:relative')}>
                  {c.sortable && onSort ? (
                    <button type="button" onClick={() => onSort({ key: c.key!, desc: sorted ? !sort!.desc : !!right })}
                      className={cx('-my-1 inline-flex max-w-full items-center align-top gap-1 rounded py-1 hover:text-ink', sorted && 'text-ink', right && 'flex-row-reverse')}>
                      <span className="truncate">{c.header}</span>
                      <Icon name="chevron" className={cx('size-3.5 shrink-0', !sorted && 'opacity-0', sort?.desc ? 'rotate-90' : '-rotate-90')} />
                    </button>
                  ) : c.header || <span className="sr-only">Actions</span>}
                  {onWidths && c.key && i !== last && <ResizeHandle label={c.header} width={widths?.[c.key]} onWidth={(w, from) => resize(c.key!, w, from)} />}
                </th>
              )
            })}
          </tr>
        </thead>
        <tbody className="divide-y divide-rule">
          {rows?.map((row) => (
            <tr key={row.id} className={cx(onRowClick && 'group row-link', selected?.has(row.id) && 'bg-accent-50')} tabIndex={onRowClick ? 0 : undefined}
              onClick={onRowClick && ((e) => { if (!ownControl(e)) onRowClick(row) })}
              onKeyDown={onRowClick && ((e) => {
                if (e.key !== 'Enter' || e.target !== e.currentTarget) return
                e.preventDefault() // or the same key press would go on to click the button a dialog focuses as it opens
                onRowClick(row)
              })}>
              {pick && (
                <td className={cx(pickCell, 'max-sm:bg-surface')}>
                  <label className="-my-1 -ml-5 grid size-11 place-items-center"><input type="checkbox" aria-label={`Pick ${rowLabel?.(row) ?? 'this row'}`} checked={selected.has(row.id)} onChange={(e) => toggle([row.id], e.target.checked)} /></label>
                </td>
              )}
              {columns.map((c, i) => <td key={c.key ?? i} className={cx('px-3 py-2.5', i === main && 'max-sm:bg-surface', look(c, i))}>{c.cell(row)}</td>)}
            </tr>
          ))}
          {loading && !rows && Array.from({ length: 6 }, (_, r) => (
            <tr key={r} aria-hidden>{pick && <td className={pickCell} />}{columns.map((c, i) => <td key={i} className={`px-3 py-3.5 ${look(c, i)}`}><span className={`skeleton h-4 ${i === main ? 'w-24' : 'w-3/4'}`} /></td>)}</tr>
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
