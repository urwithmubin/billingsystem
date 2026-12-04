import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { Link } from 'react-router-dom'
import { api, json } from '../../lib/api'
import { date, money } from '../../lib/format'
import { useSave } from '../../lib/useSave'
import { useUrlFilters } from '../../components/ListFilters'
import { DataTable } from '../../components/DataTable'
import { Alert, Button, Card, Field, Input, Modal } from '../../components/ui'
import { download } from '../reports/download'
import { Totals } from '../reports/ReportHeader'
import { sourceLinks, type AccountingExport, type Entry, type Voucher } from './accountingTypes'

const monthStart = () => {
  const d = new Date()
  return new Date(d.getFullYear(), d.getMonth() - 1, 1).toLocaleDateString('en-CA')
}
const monthEnd = () => {
  const d = new Date()
  return new Date(d.getFullYear(), d.getMonth(), 0).toLocaleDateString('en-CA')
}

/** Preview vouchers for a period, export the ones not yet sent, and record the accounting system's voucher numbers. */
export function ExportsPage() {
  const filters = useUrlFilters()
  const from = filters.get('from') || monthStart()
  const to = filters.get('to') || monthEnd()
  const pendingOnly = filters.get('all') !== 'true'
  const path = `/accounting/vouchers?from=${from}&to=${to}${pendingOnly ? '&pending=true' : ''}`
  const vouchers = useQuery({ queryKey: ['accounting-vouchers', path], queryFn: () => api<Voucher[]>(path) })
  const exports = useQuery({ queryKey: ['accounting-exports'], queryFn: () => api<AccountingExport[]>('/accounting/exports') })
  const [shown, setShown] = useState<Voucher | null>(null)
  const [batch, setBatch] = useState<AccountingExport | null>(null)
  const [done, setDone] = useState<AccountingExport | null>(null)
  const run = useSave(() => api<AccountingExport>('/accounting/exports', json({ from, to })), [['accounting-vouchers'], ['accounting-exports']], (x) => setDone(x))

  const rows = vouchers.data?.map((v) => ({ ...v, id: `${v.sourceType}:${v.sourceId}` }))
  const pending = vouchers.data?.filter((v) => !v.exportNo) ?? []
  const unmapped = pending.filter((v) => !v.mapped)
  const unbalanced = pending.filter((v) => !v.balanced)
  const missing = [...new Set(unmapped.flatMap((v) => v.lines.filter((l) => !l.ledger).map((l) => l.type)))]

  return (
    <div className="space-y-6">
      <div>
        <h1 className="text-2xl font-semibold text-slate-900">Voucher export</h1>
        <p className="mt-1 text-sm text-slate-500">Posted invoices, credit notes, receipts, expenses and payments as double-entry vouchers, for import into Tally or any other accounting package. Each document is exported once.</p>
      </div>

      <Card>
        <div className="flex flex-wrap items-end gap-4">
          <Field label="From"><Input type="date" value={from} onChange={(e) => filters.set('from', e.target.value)} /></Field>
          <Field label="To"><Input type="date" value={to} onChange={(e) => filters.set('to', e.target.value)} /></Field>
          <label className="flex items-center gap-2 pb-2 text-sm">
            <input type="checkbox" checked={!pendingOnly} onChange={(e) => filters.set('all', e.target.checked ? 'true' : '')} />
            Include already exported
          </label>
          <div className="ml-auto flex flex-wrap gap-2 pb-0.5">
            <Button variant="secondary" onClick={() => download(`${path}&format=xlsx`, `vouchers-${from}-${to}.xlsx`)}>Preview in Excel</Button>
            <Button disabled={run.isPending || pending.length === 0 || unmapped.length > 0 || unbalanced.length > 0} onClick={() => { setDone(null); run.mutate(undefined) }}>
              Export {pending.length || ''} voucher{pending.length === 1 ? '' : 's'}
            </Button>
          </div>
        </div>
        {unmapped.length > 0 && (
          <p className="mt-4 rounded-md border border-amber-200 bg-amber-50 px-3 py-2 text-sm text-amber-900">
            {unmapped.length} voucher{unmapped.length === 1 ? ' uses' : 's use'} ledgers that are not mapped yet.{' '}
            <Link className="font-medium underline" to={`/accounting/mappings${missing[0] && missing[0] !== 'customer' ? `?type=${missing[0]}` : ''}`}>Map ledgers</Link>
          </p>
        )}
        {run.problem && <div className="mt-4"><Alert>{run.problem.title}{run.problem.detail && <span className="block text-xs">{run.problem.detail}</span>}</Alert></div>}
        {done && (
          <p role="status" className="mt-4 rounded-md bg-green-50 px-3 py-2 text-sm text-green-800">
            {done.exportNo}: {done.documents} vouchers exported.{' '}
            <button type="button" className="font-medium underline" onClick={() => download(`/accounting/exports/${done.id}/file`, `${done.exportNo}.csv`)}>Download CSV</button>
          </p>
        )}
        {vouchers.data && (
          <Totals cells={[
            ['Vouchers', vouchers.data.length],
            ['Debit total', `₹${money(vouchers.data.reduce((s, v) => s + v.debit, 0))}`],
            ['Not mapped', unmapped.length],
            ['Exported', vouchers.data.length - pending.length],
          ]} />
        )}
      </Card>

      <Card title="Vouchers">
        <DataTable
          rows={rows}
          loading={vouchers.isLoading}
          empty={pendingOnly ? 'Nothing left to export in this period.' : 'No posted documents in this period.'}
          onRowClick={(v) => setShown(v)}
          columns={[
            { header: 'Date', cell: (v) => date(v.date), className: 'whitespace-nowrap' },
            { header: 'Type', cell: (v) => v.voucherType, className: 'hidden sm:table-cell' },
            { header: 'Document', cell: (v) => <span className="font-medium text-slate-900">{v.documentNo}</span> },
            { header: 'Party', cell: (v) => v.party, className: 'hidden md:table-cell' },
            { header: 'Amount', cell: (v) => money(v.debit), className: 'text-right tabular-nums' },
            {
              header: 'State',
              cell: (v) => v.exportNo
                ? <span className="text-xs text-slate-600">{v.exportNo}{v.externalReference && <span className="block text-slate-500">{v.externalReference}</span>}</span>
                : !v.mapped ? <span className="text-xs font-medium text-amber-700">Needs mapping</span>
                : !v.balanced ? <span className="text-xs font-medium text-red-700">Does not balance</span>
                : <span className="text-xs text-green-700">Ready</span>,
            },
          ]}
        />
      </Card>

      <Card title="Export history">
        <DataTable
          rows={exports.data}
          loading={exports.isLoading}
          empty="Nothing exported yet."
          columns={[
            { header: 'Batch', cell: (x) => <span className="font-medium text-slate-900">{x.exportNo}</span>, className: 'whitespace-nowrap' },
            { header: 'Period', cell: (x) => `${date(x.from)} – ${date(x.to)}`, className: 'hidden md:table-cell whitespace-nowrap' },
            { header: 'Vouchers', cell: (x) => x.documents, className: 'text-right' },
            { header: 'Debit total', cell: (x) => money(x.totalDebit), className: 'text-right tabular-nums hidden sm:table-cell' },
            { header: 'References', cell: (x) => `${x.referenced} of ${x.documents}`, className: 'text-right hidden lg:table-cell' },
            { header: 'By', cell: (x) => <>{x.createdByName}<span className="block text-xs text-slate-500">{date(x.createdAt.slice(0, 10))}</span></>, className: 'hidden xl:table-cell whitespace-nowrap' },
            {
              header: '', className: 'text-right whitespace-nowrap',
              cell: (x) => <>
                <Button variant="ghost" onClick={() => download(`/accounting/exports/${x.id}/file`, `${x.exportNo}.csv`)}>CSV</Button>
                <Button variant="ghost" onClick={() => download(`/accounting/exports/${x.id}/file?format=xlsx`, `${x.exportNo}.xlsx`)}>Excel</Button>
                <Button variant="secondary" onClick={() => setBatch(x)}>References</Button>
              </>,
            },
          ]}
        />
      </Card>

      <Modal title={shown ? `${shown.voucherType} voucher ${shown.documentNo}` : ''} open={shown !== null} onClose={() => setShown(null)}>
        {shown && <VoucherDetail voucher={shown} />}
      </Modal>
      <Modal title={batch ? `References for ${batch.exportNo}` : ''} open={batch !== null} onClose={() => setBatch(null)}>
        {batch && <References batch={batch} />}
      </Modal>
    </div>
  )
}

function VoucherDetail({ voucher: v }: { voucher: Voucher }) {
  const link = sourceLinks[v.sourceType]?.(v.sourceId)
  return (
    <div className="space-y-4 text-sm">
      <p className="text-slate-600">
        {v.narration} · {date(v.date)}{v.costCentre && <> · cost centre <strong>{v.costCentre}</strong></>}
        {link && <> · <Link className="text-brand-700 underline" to={link}>Open document</Link></>}
      </p>
      <div className="-mx-5 overflow-x-auto">
        <table className="w-full text-left">
          <thead className="bg-slate-50 text-xs tracking-wide text-slate-500 uppercase">
            <tr><th className="px-5 py-2 font-medium">Ledger</th><th className="px-5 py-2 text-right font-medium">Debit</th><th className="px-5 py-2 text-right font-medium">Credit</th></tr>
          </thead>
          <tbody className="divide-y divide-slate-100">
            {v.lines.map((l, i) => (
              <tr key={i}>
                <td className="px-5 py-2">
                  {l.ledger ? <span className="text-slate-900">{l.ledger}</span> : <span className="font-medium text-amber-700">Not mapped</span>}
                  {l.ledger !== l.name && <span className="block text-xs text-slate-500">{l.name}</span>}
                </td>
                <td className="px-5 py-2 text-right tabular-nums">{l.debit ? money(l.debit) : ''}</td>
                <td className="px-5 py-2 text-right tabular-nums">{l.credit ? money(l.credit) : ''}</td>
              </tr>
            ))}
            <tr className="font-semibold">
              <td className="px-5 py-2">Total</td>
              <td className="px-5 py-2 text-right tabular-nums">{money(v.debit)}</td>
              <td className="px-5 py-2 text-right tabular-nums">{money(v.credit)}</td>
            </tr>
          </tbody>
        </table>
      </div>
      {v.exportNo && <p className="text-slate-600">Exported in {v.exportNo}{v.externalReference ? `, posted as ${v.externalReference}` : ''}.</p>}
    </div>
  )
}

/** The accounting system's own voucher number for each document, so a posting can be traced both ways. */
function References({ batch }: { batch: AccountingExport }) {
  const entries = useQuery({ queryKey: ['accounting-entries', batch.id], queryFn: () => api<Entry[]>(`/accounting/exports/${batch.id}/entries`) })
  const [edits, setEdits] = useState<Record<string, string>>({})
  const save = useSave(async () => {
    for (const [id, ref] of Object.entries(edits)) await api<void>(`/accounting/entries/${id}/reference`, json({ externalReference: ref }, 'PUT'))
  }, [['accounting-entries', batch.id], ['accounting-exports'], ['accounting-vouchers']], () => setEdits({}))
  const changed = Object.keys(edits).length

  return (
    <div className="space-y-4">
      <p className="text-sm text-slate-600">After importing the file, note the voucher number your accounting package gave each document.</p>
      <div className="-mx-5 overflow-x-auto">
        <table className="w-full text-left text-sm">
          <thead className="bg-slate-50 text-xs tracking-wide text-slate-500 uppercase">
            <tr><th className="px-5 py-2 font-medium">Document</th><th className="px-5 py-2 text-right font-medium">Amount</th><th className="px-5 py-2 font-medium">Their reference</th></tr>
          </thead>
          <tbody className="divide-y divide-slate-100">
            {entries.data?.map((e) => (
              <tr key={e.id}>
                <td className="px-5 py-2"><span className="text-slate-900">{e.documentNo}</span><span className="block text-xs text-slate-500">{date(e.date)}</span></td>
                <td className="px-5 py-2 text-right tabular-nums">{money(e.amount)}</td>
                <td className="px-5 py-1.5">
                  <Input aria-label={`Reference for ${e.documentNo}`} maxLength={100} value={edits[e.id] ?? e.externalReference ?? ''}
                    onChange={(ev) => setEdits({ ...edits, [e.id]: ev.target.value })} />
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      {save.problem && <Alert>{save.problem.title}</Alert>}
      <div className="flex justify-end"><Button disabled={!changed || save.isPending} onClick={() => save.mutate(undefined)}>Save references</Button></div>
    </div>
  )
}
