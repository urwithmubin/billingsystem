import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { api, json } from '../../lib/api'
import { useSave } from '../../lib/useSave'
import { useUrlFilters } from '../../components/ListFilters'
import { Alert, Button, Card, Input, Notice, PageHeader, SearchInput, Tabs } from '../../components/ui'
import { mappingTypes, type MappingRow, type MappingSummary } from './accountingTypes'

/** Which ledger in the accounting package each customer, vendor, tax, bank/cash mode and so on posts to (PRD section 31). */
export function MappingsPage() {
  const filters = useUrlFilters()
  const type = mappingTypes[filters.get('type')] ? filters.get('type') : 'customer'
  const summary = useQuery({ queryKey: ['accounting-mappings'], queryFn: () => api<MappingSummary[]>('/accounting/mappings') })
  const rows = useQuery({ queryKey: ['accounting-mappings', type], queryFn: () => api<MappingRow[]>(`/accounting/mappings/${type}`) })
  const [edits, setEdits] = useState<Record<string, string>>({})
  const [search, setSearch] = useState('')
  const [saved, setSaved] = useState(false)
  const save = useSave(() => api<void>(`/accounting/mappings/${type}`, json(Object.entries(edits).map(([key, ledger]) => ({ key, ledger })), 'PUT')),
    [['accounting-mappings']], () => { setEdits({}); setSaved(true) })

  const changed = Object.keys(edits).length
  const value = (r: MappingRow) => edits[r.key] ?? r.ledger ?? ''
  const edit = (key: string, ledger: string) => { setSaved(false); setEdits((e) => ({ ...e, [key]: ledger })) }
  const term = search.trim().toLowerCase()
  const visible = rows.data?.filter((r) => !term || `${r.code} ${r.name} ${value(r)}`.toLowerCase().includes(term))
  const blanks = rows.data?.filter((r) => !value(r)) ?? []

  function pick(next: string) {
    if (changed && !window.confirm('Discard unsaved ledger changes?')) return
    setEdits({})
    setSearch('')
    setSaved(false)
    filters.set('type', next === 'customer' ? '' : next)
  }

  return (
    <div className="space-y-6">
      <PageHeader title="Ledger mapping" subtitle="Type the ledger name exactly as it appears in your accounting package. Vouchers cannot be exported until every ledger they use is mapped." />

      <Tabs label="Ledger types" value={type} onChange={pick} items={Object.entries(mappingTypes).map(([key, t]) => {
        const s = summary.data?.find((x) => x.type === key)
        return [key as keyof typeof mappingTypes, s ? `${t.label} (${s.mapped} of ${s.total})` : t.label] as const
      })} />

      <Card
        title={mappingTypes[type].label}
        actions={
          <div className="flex flex-wrap items-center gap-2">
            {blanks.length > 0 && <Button variant="ghost" onClick={() => blanks.forEach((r) => edit(r.key, r.name))} title="Fill every blank ledger with the record's own name">Use names for {blanks.length} blank</Button>}
            <Button disabled={!changed || save.isPending} onClick={() => save.mutate(undefined)}>{changed ? `Save ${changed} change${changed === 1 ? '' : 's'}` : 'Save'}</Button>
          </div>
        }
      >
        <p className="-mt-1 mb-4 text-sm text-muted">{mappingTypes[type].hint}</p>
        {save.problem && <div className="mb-4"><Alert>{save.problem.errors ? Object.values(save.problem.errors).flat().join(' ') : save.problem.title}</Alert></div>}
        {saved && <div className="mb-4"><Notice tone="good">Ledgers saved.</Notice></div>}
        {(rows.data?.length ?? 0) > 10 && (
          <div className="mb-4"><SearchInput placeholder="Search" value={search} onChange={(e) => setSearch(e.target.value)} /></div>
        )}
        <div className="relative -mx-5 overflow-x-auto first:-mt-5 last:-mb-5">
          <table className="w-full text-left text-sm">
            <thead className="table-head">
              <tr><th className="px-5 py-2.5 font-medium">Code</th><th className="px-5 py-2.5 font-medium">Name</th><th className="px-5 py-2.5 font-medium">Ledger</th></tr>
            </thead>
            <tbody className="divide-y divide-rule">
              {rows.isLoading && <tr><td colSpan={3} className="px-5 py-6 text-muted">Loading…</td></tr>}
              {visible?.length === 0 && <tr><td colSpan={3} className="px-5 py-6 text-muted">Nothing to map here yet.</td></tr>}
              {visible?.map((r) => (
                <tr key={r.key} className={edits[r.key] !== undefined ? 'bg-warn-tint/50' : ''}>
                  <td className="px-5 py-2 whitespace-nowrap text-ink-2">{r.code}</td>
                  <td className="px-5 py-2 text-ink">{r.name}</td>
                  <td className="w-1/2 px-5 py-1.5">
                    <Input aria-label={`Ledger for ${r.name}`} maxLength={200} placeholder={type === 'project' ? `Cost centre (default ${r.code})` : 'Not mapped'}
                      value={value(r)} onChange={(e) => edit(r.key, e.target.value)} />
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </Card>
    </div>
  )
}
