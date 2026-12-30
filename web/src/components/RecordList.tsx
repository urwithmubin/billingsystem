import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useDeferredValue, useState, type ReactNode } from 'react'
import { useNavigate } from 'react-router-dom'
import { ApiError, api } from '../lib/api'
import type { Paged } from '../lib/types'
import { count, today } from '../lib/format'
import { useList } from '../lib/options'
import { download } from '../pages/reports/download'
import { DataTable, Pager, type Column } from './DataTable'
import { useUrlFilters } from './ListFilters'
import { ActionMenu, Button, DialogFooter, IconButton, ListCard, Modal, Notice, PageHeader, SearchInput, Select, StatusTabs, type MenuItem, type Tone } from './ui'

/** A column the user can hide. `extra` columns start hidden. */
export type ListColumn<T> = Column<T> & { key: string; extra?: boolean }

/** An action on the picked rows. It runs for the rows it fits; the others are left alone. */
export type BulkAction<T> = { label: string; fits: (row: T) => boolean; run: (row: T) => Promise<unknown>; done: string; confirm?: string }

/** Opens one new record for all the picked rows, or says why it cannot. */
export type BulkLink<T> = { label: string; to: (rows: T[]) => string; problem: (rows: T[]) => string | null }

type Layout = { hidden?: string[]; shown?: string[]; widths?: Record<string, number> }

/** What the user did to a list's columns, kept in this browser. */
function useLayout(name: string) {
  const key = `list.${name}`
  const [layout, setLayout] = useState<Layout>(() => {
    try {
      return JSON.parse(localStorage.getItem(key) ?? '{}') as Layout
    } catch {
      return {}
    }
  })
  const change = (patch: Layout) => {
    const next = { ...layout, ...patch }
    setLayout(next)
    try {
      localStorage.setItem(key, JSON.stringify(next))
    } catch { /* The change then lasts until the page is closed. */ }
  }
  return [layout, change] as const
}

function ColumnsDialog<T>({ columns, visible, onSave, onClose }: { columns: ListColumn<T>[]; visible: (c: ListColumn<T>) => boolean; onSave: (keys: Set<string>) => void; onClose: () => void }) {
  const [keys, setKeys] = useState(() => new Set(columns.filter(visible).map((c) => c.key)))
  return (
    <Modal title="Customise columns" open onClose={onClose}>
      <div className="space-y-4">
        <fieldset>
          <legend className="mb-2 text-sm text-ink-2">Pick the columns to show. This applies to you, in this browser.</legend>
          <div className="grid gap-x-6 sm:grid-cols-2">
            {columns.map((c) => (
              <label key={c.key} className="flex min-h-10 items-center gap-2.5 text-sm">
                <input type="checkbox" checked={keys.has(c.key)} disabled={c.main} onChange={(e) => {
                  const next = new Set(keys)
                  if (e.target.checked) next.add(c.key)
                  else next.delete(c.key)
                  setKeys(next)
                }} />
                <span>{c.header}{c.main && <span className="text-muted">, always shown</span>}</span>
              </label>
            ))}
          </div>
        </fieldset>
        <DialogFooter>
          <Button type="button" variant="secondary" onClick={() => setKeys(new Set(columns.filter((c) => !c.extra).map((c) => c.key)))}>Use the standard columns</Button>
          <Button type="button" onClick={() => { onSave(keys); onClose() }}>Save</Button>
        </DialogFooter>
      </div>
    </Modal>
  )
}

/**
 * A list of documents: status tabs, search, customer filter, sorting, picking rows, choosing and resizing columns, and
 * an options menu with sorting, export and refresh. The filters and the order are in the address.
 */
export function RecordList<T extends { id: string; status: number }>({ path, title, noun, statuses, columns, to, rowLabel, search: searchLabel, sorts, byCustomer = true, empty, emptyAction, actions, menu = [], bulk = [], link, children }: {
  /** The API path, which is also the key of its queries. */
  path: string
  title: string
  noun: [one: string, many: string]
  statuses: Record<number, { label: string; tone: Tone }>
  columns: ListColumn<T>[]
  to: (row: T) => string
  rowLabel: (row: T) => string
  search: string
  /** Orders offered in the menu, besides those of sortable columns. */
  sorts?: [key: string, label: string][]
  byCustomer?: boolean
  empty: string
  emptyAction?: ReactNode
  actions?: ReactNode
  /** The page's own menu items, between sorting and export. */
  menu?: (false | MenuItem)[]
  bulk?: BulkAction<T>[]
  link?: BulkLink<T>
  /** Shown between the title and the list. */
  children?: ReactNode
}) {
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const [page, setPage] = useState(1)
  const [search, setSearch] = useState('')
  const [picked, setPicked] = useState<Set<string>>(new Set())
  const [choosing, setChoosing] = useState(false)
  const [confirming, setConfirming] = useState<BulkAction<T> | null>(null)
  const [busy, setBusy] = useState('')
  const [message, setMessage] = useState<{ tone: 'good' | 'bad'; text: string } | null>(null)
  const [layout, setLayout] = useLayout(path.slice(1))
  const term = useDeferredValue(search)
  const reset = () => { setPage(1); setPicked(new Set()) }
  const filters = useUrlFilters(reset)
  const customers = useList('/customers', byCustomer)

  const query = new URLSearchParams({ search: term })
  for (const key of ['status', 'customerId', 'from', 'to', 'sort', 'desc']) if (filters.get(key)) query.set(key, filters.get(key))
  const paged = `${query}&page=${page}&pageSize=25`
  const rows = useQuery({ queryKey: [path, 'list', paged], queryFn: () => api<Paged<T>>(`${path}?${paged}`) })
  const items = rows.data?.items
  const chosen = items?.filter((r) => picked.has(r.id)) ?? []
  const filtered = !!term || ['status', 'customerId', 'from', 'to'].some((k) => filters.get(k))

  const visible = (c: ListColumn<T>) => !!c.main || (c.extra ? !!layout.shown?.includes(c.key) : !layout.hidden?.includes(c.key))
  const sort = { key: filters.get('sort') || 'date', desc: filters.get('sort') ? filters.get('desc') === 'true' : true }
  const sortBy = (next: { key: string; desc: boolean }) => {
    const params = new URLSearchParams(filters.params)
    params.set('sort', next.key)
    params.set('desc', String(next.desc))
    filters.replace(params)
  }
  const orders = [...columns.filter((c) => c.sortable).map((c): [string, string] => [c.key, c.header]), ...(sorts ?? []), ['created', 'Created time'] as [string, string]]

  async function save(format: 'xlsx' | 'csv', only: T[] = []) {
    setMessage(null)
    setBusy('Preparing the file')
    try {
      const ids = only.map((r) => `&ids=${r.id}`).join('')
      await download(`${path}?${query}&format=${format}${ids}`, `${path.slice(1)}-${today()}.${format}`)
    } catch (e) {
      setMessage({ tone: 'bad', text: (e instanceof ApiError && e.problem.title) || 'The file could not be made. Try again.' })
    } finally {
      setBusy('')
    }
  }

  async function runBulk(action: BulkAction<T>) {
    const fit = chosen.filter(action.fits)
    setConfirming(null)
    setMessage(null)
    setBusy('Working')
    const failed: string[] = []
    for (const row of fit) {
      try {
        await action.run(row)
      } catch (e) {
        failed.push(`${rowLabel(row)}: ${(e instanceof ApiError && e.problem.title) || 'something went wrong'}`)
      }
    }
    setBusy('')
    setPicked(new Set())
    const good = fit.length - failed.length
    setMessage(failed.length
      ? { tone: 'bad', text: `${good ? `${count(good, ...noun)} ${action.done}. ` : ''}Not done: ${failed.join('; ')}` }
      : { tone: 'good', text: `${count(good, ...noun)} ${action.done}.` })
    await queryClient.invalidateQueries({ queryKey: [path] })
  }

  const exports = (only?: T[]): MenuItem[] => [
    { label: 'Excel (.xlsx)', onSelect: () => void save('xlsx', only) },
    { label: 'CSV (.csv)', onSelect: () => void save('csv', only) },
  ]

  return (
    <div className="space-y-6">
      <PageHeader title={title} actions={<>
        {actions}
        <ActionMenu label="List options" items={[
          { label: 'Sort by', icon: 'sort', items: orders.map(([key, label]) => ({ label, checked: sort.key === key, onSelect: () => sortBy({ key, desc: sort.key === key ? !sort.desc : ['date', 'amount', 'created'].includes(key) }) })) },
          ...menu,
          { label: filtered ? 'Export this view' : 'Export', icon: 'download', disabled: !rows.data?.total, items: exports() },
          { label: 'Customise columns', icon: 'columns', onSelect: () => setChoosing(true) },
          { label: 'Refresh list', icon: 'refresh', onSelect: () => void queryClient.invalidateQueries({ queryKey: [path] }) },
          { label: 'Reset column width', disabled: !Object.keys(layout.widths ?? {}).length, icon: 'expand', onSelect: () => setLayout({ widths: {} }) },
        ]} />
      </>} />
      {children}
      {message && <Notice tone={message.tone} action={<IconButton icon="x" label="Dismiss" className="-my-1.5" onClick={() => setMessage(null)} />}>{message.text}</Notice>}
      <ListCard
        tabs={<StatusTabs labels={statuses} value={filters.get('status')} onChange={(v) => filters.set('status', v)} />}
        search={<SearchInput className="w-full sm:w-80" placeholder={searchLabel} value={search} onChange={(e) => { setSearch(e.target.value); reset() }} />}
        filters={<>
          {byCustomer && (
            <Select aria-label="Customer" className="w-44" value={filters.get('customerId')} onChange={(e) => filters.set('customerId', e.target.value)}>
              <option value="">All customers</option>
              {customers.map((c) => <option key={c.id} value={c.id}>{c.code} · {c.legalName}</option>)}
            </Select>
          )}
          <IconButton icon="columns" label="Customise columns" onClick={() => setChoosing(true)} />
        </>}
        count={busy ? `${busy}…` : rows.data ? count(rows.data.total, ...noun) : ''}
      >
        {chosen.length > 0 && (
          <div role="region" aria-label="Picked rows" className="-mx-5 -mt-5 flex flex-wrap items-center gap-2 border-b border-rule bg-accent-50 px-5 py-2">
            <p className="mr-2 text-sm font-medium text-accent-800" aria-live="polite">{chosen.length} picked</p>
            {link && <Button type="button" variant="secondary" disabled={!!busy} onClick={() => {
              const problem = link.problem(chosen)
              if (problem) setMessage({ tone: 'bad', text: problem })
              else navigate(link.to(chosen))
            }}>{link.label}</Button>}
            {bulk.map((b) => {
              const fit = chosen.filter(b.fits).length
              return <Button key={b.label} type="button" variant="secondary" disabled={!fit || !!busy} onClick={() => (b.confirm ? setConfirming(b) : void runBulk(b))}>{b.label}{fit > 0 && fit < chosen.length ? ` (${fit})` : ''}</Button>
            })}
            <Button type="button" variant="secondary" disabled={!!busy} onClick={() => void save('xlsx', chosen)}>Export to Excel</Button>
            <Button type="button" variant="ghost" onClick={() => setPicked(new Set())}>Clear</Button>
          </div>
        )}
        <DataTable
          rows={items} loading={rows.isLoading} error={rows.isError}
          columns={columns.filter(visible)}
          onRowClick={(r) => navigate(to(r))}
          sort={sort} onSort={sortBy}
          selected={picked} onSelected={setPicked} rowLabel={rowLabel}
          widths={layout.widths} onWidths={(widths) => setLayout({ widths })}
          empty={filtered ? `No ${noun[1]} match. Change the search or the filters.` : empty}
          emptyAction={filtered ? undefined : emptyAction}
        />
        {rows.data && <Pager page={page} pageSize={rows.data.pageSize} total={rows.data.total} onPage={(p) => { setPage(p); setPicked(new Set()) }} />}
      </ListCard>
      {choosing && (
        <ColumnsDialog columns={columns} visible={visible} onClose={() => setChoosing(false)} onSave={(keys) => setLayout({
          hidden: columns.filter((c) => !c.extra && !keys.has(c.key)).map((c) => c.key), shown: columns.filter((c) => c.extra && keys.has(c.key)).map((c) => c.key), widths: {},
        })} />
      )}
      {confirming && (
        <Modal title={confirming.label} open onClose={() => setConfirming(null)}>
          <div className="space-y-4">
            <p className="text-sm text-ink-2">{confirming.confirm} This affects {count(chosen.filter(confirming.fits).length, ...noun)}.</p>
            <DialogFooter><Button type="button" variant="danger" onClick={() => void runBulk(confirming)}>{confirming.label}</Button></DialogFooter>
          </div>
        </Modal>
      )}
    </div>
  )
}
