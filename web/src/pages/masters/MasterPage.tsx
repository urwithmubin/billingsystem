import { useQuery } from '@tanstack/react-query'
import { useDeferredValue, useState, type FormEvent, type ReactNode } from 'react'
import { api, json } from '../../lib/api'
import type { Paged } from '../../lib/types'
import { useSave } from '../../lib/useSave'
import { useAccess } from '../../lib/access'
import { DataTable, Pager, type Column } from '../../components/DataTable'
import { ImportDialog } from '../../components/ImportDialog'
import { Alert, Button, DialogFooter, Field, Input, ListCard, Modal, PageHeader, SearchInput, Select, StatusBadge, Textarea, fieldErrors } from '../../components/ui'

/* eslint-disable @typescript-eslint/no-explicit-any */
export type Row = { id: string; code: string; status: 1 | 2; rowVersion: number; [key: string]: any }
export type Form = Record<string, any>

export type FieldDef = {
  name: string
  label: string
  type?: 'text' | 'number' | 'date' | 'checkbox' | 'textarea' | 'select'
  required?: boolean
  hint?: string
  span?: boolean
  /** Options from an API list (value = id) or a fixed list. */
  options?: { path: string; label?: (row: Row) => string } | { value: string | number; label: string }[]
  visible?: (form: Form) => boolean
}

export type MasterConfig = {
  title: string
  singular: string
  path: string
  view: string[]
  manage: string
  columns: Column<Row>[]
  fields: FieldDef[]
  defaults?: Form
  /** Converts the form to the request body (defaults to the form itself). */
  toRequest?: (form: Form) => Form
  /** Converts a row to the form (defaults to the row itself). */
  toForm?: (row: Row) => Form
  /** Extra editor sections for child rows (brands, components, documents). */
  extra?: (form: Form, setForm: (form: Form) => void, row: Row | null) => ReactNode
  /** The API accepts a spreadsheet import at {path}/import. */
  importable?: boolean
}

export const get = (obj: Form, path: string): any => path.split('.').reduce<any>((o, k) => o?.[k], obj)
export function set(obj: Form, path: string, value: unknown): Form {
  const [head, ...rest] = path.split('.')
  return { ...obj, [head]: rest.length ? set(obj[head] ?? {}, rest.join('.'), value) : value }
}

export function useOptions(options: FieldDef['options']) {
  const path = options && !Array.isArray(options) ? options.path : null
  const query = useQuery({ queryKey: ['options', path], queryFn: () => api<Paged<Row>>(`${path}?pageSize=200&status=active`), enabled: !!path, staleTime: 30_000 })
  if (Array.isArray(options)) return options
  if (!options || !query.data) return []
  return query.data.items.map((r) => ({ value: r.id, label: options.label ? options.label(r) : `${r.code} · ${r.name ?? r.legalName ?? ''}` }))
}

function FieldInput({ field, form, setForm, error }: { field: FieldDef; form: Form; setForm: (f: Form) => void; error?: string[] }) {
  const options = useOptions(field.options)
  const value = get(form, field.name)
  const update = (v: unknown) => setForm(set(form, field.name, v))
  if (field.visible && !field.visible(form)) return null

  if (field.type === 'checkbox') {
    return (
      <label className="flex items-center gap-2 self-end pb-2 text-sm">
        <input type="checkbox" checked={!!value} onChange={(e) => update(e.target.checked)} /> {field.label}
      </label>
    )
  }

  let control: ReactNode
  if (field.options) {
    control = (
      <Select value={value ?? ''} onChange={(e) => update(e.target.value === '' ? null : isNaN(Number(e.target.value)) || typeof options[0]?.value === 'string' ? e.target.value : Number(e.target.value))} required={field.required}>
        <option value="">{field.required ? 'Select…' : '–'}</option>
        {options.map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
      </Select>
    )
  } else if (field.type === 'textarea') {
    control = <Textarea value={value ?? ''} onChange={(e) => update(e.target.value)} />
  } else {
    control = (
      <Input
        type={field.type ?? 'text'}
        step={field.type === 'number' ? 'any' : undefined}
        value={value ?? ''}
        required={field.required}
        onChange={(e) => update(field.type === 'number' ? (e.target.value === '' ? null : Number(e.target.value)) : e.target.value || null)}
      />
    )
  }

  return <Field label={field.label} error={error} hint={field.hint} className={field.span ? 'sm:col-span-2' : ''}>{control}</Field>
}

export function MasterPage({ config }: { config: MasterConfig }) {
  const { can } = useAccess()
  const [search, setSearch] = useState('')
  const [page, setPage] = useState(1)
  const [editing, setEditing] = useState<Row | 'new' | null>(null)
  const [importing, setImporting] = useState(false)
  const term = useDeferredValue(search)
  const rows = useQuery({
    queryKey: [config.path, term, page],
    queryFn: () => api<Paged<Row>>(`${config.path}?search=${encodeURIComponent(term)}&page=${page}&pageSize=25`),
  })
  const manage = can(config.manage)

  return (
    <div className="space-y-6">
      <PageHeader title={config.title} actions={<>
        {manage && (
          <>
            {config.importable && <Button variant="secondary" icon="upload" onClick={() => setImporting(true)}>Import</Button>}
            <Button icon="plus" onClick={() => setEditing('new')}>New {config.singular.toLowerCase()}</Button>
          </>
        )}
      </>} />
      <ListCard
        search={<SearchInput placeholder="Search" value={search} onChange={(e) => { setSearch(e.target.value); setPage(1) }} />}
        count={rows.data ? `${rows.data.total} ${rows.data.total === 1 ? config.singular.toLowerCase() : config.title.toLowerCase()}` : ''}
      >
        <DataTable
          rows={rows.data?.items}
          loading={rows.isLoading} error={rows.isError}
          onRowClick={manage ? setEditing : undefined}
          columns={[
            { header: 'Code', cell: (r) => <span className="font-medium text-accent-700">{r.code}</span> },
            ...config.columns,
            { header: 'Status', cell: (r) => <StatusBadge active={r.status === 1} /> },
          ]}
        />
        {rows.data && <Pager page={page} pageSize={rows.data.pageSize} total={rows.data.total} onPage={setPage} />}
      </ListCard>
      {importing && <ImportDialog path={config.path} title={config.title} onClose={() => setImporting(false)} />}
      {editing && <Editor config={config} row={editing === 'new' ? null : editing} onClose={() => setEditing(null)} />}
    </div>
  )
}

function Editor({ config, row, onClose }: { config: MasterConfig; row: Row | null; onClose: () => void }) {
  const [form, setForm] = useState<Form>(() => row ? { ...(config.toForm ? config.toForm(row) : row), active: row.status === 1 } : { ...config.defaults, active: true })
  const save = useSave(() => {
    const body = { ...(config.toRequest ? config.toRequest(form) : form), status: form.active ? 1 : 2, rowVersion: row?.rowVersion }
    return row ? api(`${config.path}/${row.id}`, json(body, 'PUT')) : api(config.path, json(body))
  }, [[config.path], ['options']], onClose)

  function submit(e: FormEvent) {
    e.preventDefault()
    save.mutate(undefined)
  }

  const errorFor = (name: string) => fieldErrors(save.problem?.errors, name) ?? fieldErrors(save.problem?.errors, name.split('.').pop()!)
  const fields: FieldDef[] = [{ name: 'code', label: 'Code', required: true }, ...config.fields]

  return (
    <Modal title={row ? `Edit ${row.code}` : `New ${config.singular.toLowerCase()}`} open sheet onClose={onClose}>
      <form onSubmit={submit} className="space-y-4">
        {save.problem && !save.problem.errors && <Alert>{save.problem.title}</Alert>}
        <div className="grid gap-4 sm:grid-cols-2">
          {fields.map((f) => <FieldInput key={f.name} field={f} form={form} setForm={setForm} error={errorFor(f.name)} />)}
          <label className="flex items-center gap-2 self-end pb-2 text-sm"><input type="checkbox" checked={!!form.active} onChange={(e) => setForm({ ...form, active: e.target.checked })} /> Active</label>
        </div>
        {config.extra?.(form, setForm, row)}
        {save.problem?.errors && Object.keys(save.problem.errors).some((k) => !fields.some((f) => f.name.split('.').pop()!.toLowerCase() === k.toLowerCase())) && (
          <Alert>{Object.entries(save.problem.errors).filter(([k]) => !fields.some((f) => f.name.split('.').pop()!.toLowerCase() === k.toLowerCase())).map(([, v]) => v.join(' ')).join(' ')}</Alert>
        )}
        <DialogFooter><Button type="submit" disabled={save.isPending}>Save</Button></DialogFooter>
      </form>
    </Modal>
  )
}
