import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom'
import { api, json } from '../../lib/api'
import { useAccess } from '../../lib/access'
import { useSave } from '../../lib/useSave'
import { date, money, today } from '../../lib/format'
import { DocumentStatus } from '../../components/DocumentStatus'
import { Attachments } from '../../components/Attachments'
import { Alert, Button, Card, Field, Input, Modal } from '../../components/ui'
import { creditNoteStatuses, type CreditNote, type Invoice } from './salesTypes'

export function CreditNotePage() {
  const { id } = useParams()
  const [params] = useSearchParams()
  const note = useQuery({ queryKey: ['/credit-notes', id], queryFn: () => api<CreditNote>(`/credit-notes/${id}`), enabled: !!id })
  const invoiceId = note.data?.invoiceId ?? params.get('invoiceId')
  const invoice = useQuery({ queryKey: ['/invoices', invoiceId], queryFn: () => api<Invoice>(`/invoices/${invoiceId}`), enabled: !!invoiceId })
  if (!invoiceId && !id) return <Alert>Open a posted invoice and choose Credit note.</Alert>
  if ((id && !note.data) || !invoice.data) return <p className="text-sm text-slate-500">{note.isError || invoice.isError ? 'This credit note could not be loaded.' : 'Loading…'}</p>
  return <Editor key={note.data?.rowVersion ?? 'new'} note={note.data ?? null} invoice={invoice.data} />
}

type LineInput = { quantity: string; amount: string }

function Editor({ note, invoice }: { note: CreditNote | null; invoice: Invoice }) {
  const { can } = useAccess()
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const [creditNoteDate, setDate] = useState(note?.creditNoteDate ?? today())
  const [reason, setReason] = useState(note?.reason ?? '')
  const [inputs, setInputs] = useState<Record<number, LineInput>>(() =>
    Object.fromEntries(invoice.lines.map((l) => {
      const existing = note?.lines.find((x) => x.invoiceLineNo === l.lineNo)
      // Lines credited by amount come back with quantity 0: restore them as amounts so saving again keeps them.
      return [l.lineNo!, existing && existing.quantity > 0 ? { quantity: String(existing.quantity), amount: '' } : { quantity: '', amount: existing ? String(existing.taxableAmount) : '' }]
    })))
  const [dialog, setDialog] = useState(false)
  const [cancelReason, setCancelReason] = useState('')

  const status = note?.status ?? 1
  const editable = status === 1 && can('sales.invoices.manage')
  const lines = invoice.lines
    .map((l) => ({ invoiceLineNo: l.lineNo!, quantity: inputs[l.lineNo!]?.quantity ? Number(inputs[l.lineNo!].quantity) : null, amount: inputs[l.lineNo!]?.amount ? Number(inputs[l.lineNo!].amount) : null }))
    .filter((l) => l.quantity || l.amount)

  const save = useSave(async (then: string | null) => {
    let saved = note && !editable
      ? note
      : await api<CreditNote>(note ? `/credit-notes/${note.id}` : '/credit-notes', json({ invoiceId: invoice.id, creditNoteDate, reason, lines, rowVersion: note?.rowVersion }, note ? 'PUT' : 'POST'))
    if (then) saved = await api<CreditNote>(`/credit-notes/${saved.id}/${then}`, json({ remarks: cancelReason || null, rowVersion: saved.rowVersion }))
    return saved
  }, [['/credit-notes'], ['/invoices']], (saved) => {
    setDialog(false)
    queryClient.setQueryData(['/credit-notes', saved.id], saved)
    if (!note) navigate(`/sales/credit-notes/${saved.id}`, { replace: true })
  })
  const remove = useSave(() => api(`/credit-notes/${note!.id}`, { method: 'DELETE' }), [['/credit-notes'], ['/invoices']], () => navigate(`/sales/invoices/${invoice.id}`))
  const errors = Object.entries(save.problem?.errors ?? {})
  const shown = note

  return (
    <div className="space-y-6">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div>
          <Link to={`/sales/invoices/${invoice.id}`} className="text-sm text-brand-700 hover:underline">← Invoice {invoice.invoiceNo}</Link>
          <h1 className="mt-1 flex flex-wrap items-center gap-3 text-2xl font-semibold text-slate-900">
            {note?.creditNoteNo ?? (note ? 'Draft credit note' : 'New credit note')}
            {note && <DocumentStatus status={status} labels={creditNoteStatuses} />}
          </h1>
          <p className="mt-1 text-sm text-slate-500">{invoice.customerName} · invoice dated {date(invoice.invoiceDate)} · ₹{money(invoice.outstanding)} outstanding</p>
        </div>
        <div className="flex flex-wrap gap-2">
          {editable && <Button variant="secondary" disabled={save.isPending} onClick={() => save.mutate(null)}>Save draft</Button>}
          {editable && note && can('sales.invoices.approve') && <Button disabled={save.isPending} onClick={() => save.mutate('post')}>Post credit note</Button>}
          {note && status !== 3 && !(status === 1 && !note.creditNoteNo) && (can('sales.invoices.manage') || can('sales.invoices.cancel')) && (
            <Button variant="ghost" onClick={() => { setCancelReason(''); setDialog(true) }}>Cancel…</Button>
          )}
          {note && status === 1 && editable && <Button variant="ghost" onClick={() => remove.mutate(undefined)}>Delete draft</Button>}
        </div>
      </div>

      {save.problem && !save.problem.errors && <Alert>{save.problem.title}</Alert>}
      {errors.length > 0 && <Alert>{errors.map(([, v]) => v.join(' ')).join(' ')}</Alert>}
      {status === 3 && <Alert>Cancelled: {note?.cancelReason}</Alert>}
      {editable && note && !can('sales.invoices.approve') && <p className="text-sm text-slate-500">Someone with invoice approval rights posts this credit note.</p>}

      <Card title="Details">
        <fieldset disabled={!editable} className="grid gap-4 sm:grid-cols-[200px_1fr]">
          <Field label="Date"><Input type="date" required value={creditNoteDate} onChange={(e) => setDate(e.target.value)} /></Field>
          <Field label="Reason (printed on the credit note)"><Input required maxLength={500} value={reason} onChange={(e) => setReason(e.target.value)} placeholder="e.g. 2 units returned damaged" /></Field>
        </fieldset>
      </Card>

      <Card title="Lines to credit">
        <p className="mb-3 text-sm text-slate-500">Enter a quantity to credit part of a line at the invoiced rate, or an amount (before tax) for a price correction. GST is reversed at the rates on the invoice.</p>
        <div className="-mx-5 overflow-x-auto">
          <table className="min-w-full text-sm">
            <thead className="bg-slate-50 text-left text-xs font-medium uppercase tracking-wide text-slate-500">
              <tr>
                <th className="px-5 py-2">Invoice line</th>
                <th className="px-3 py-2 text-right">Qty invoiced</th>
                <th className="px-3 py-2 text-right">Taxable</th>
                <th className="px-3 py-2">Qty to credit</th>
                <th className="px-3 py-2">or amount</th>
                <th className="px-3 py-2 pr-5 text-right">Credited</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-slate-100">
              {invoice.lines.map((l) => {
                const credited = shown?.lines.find((x) => x.invoiceLineNo === l.lineNo)
                const input = inputs[l.lineNo!]
                const set = (patch: Partial<LineInput>) => setInputs({ ...inputs, [l.lineNo!]: { ...input, ...patch } })
                return (
                  <tr key={l.lineNo}>
                    <td className="px-5 py-2">{l.lineNo}. {l.description}{l.hsnSac && <span className="text-xs text-slate-500"> · {l.hsnSac}</span>}</td>
                    <td className="px-3 py-2 text-right tabular-nums">{l.quantity}</td>
                    <td className="px-3 py-2 text-right tabular-nums">{money(l.taxableAmount ?? 0)}</td>
                    <td className="px-3 py-2"><Input aria-label={`Line ${l.lineNo} quantity to credit`} className="w-24" type="number" step="any" min="0" max={l.quantity ?? undefined} disabled={!editable} value={input?.quantity ?? ''} onChange={(e) => set({ quantity: e.target.value })} /></td>
                    <td className="px-3 py-2"><Input aria-label={`Line ${l.lineNo} amount to credit`} className="w-28" type="number" step="any" min="0" disabled={!editable} value={input?.amount ?? ''} onChange={(e) => set({ amount: e.target.value })} /></td>
                    <td className="px-3 py-2 pr-5 text-right tabular-nums">{credited ? money(credited.lineTotal) : '–'}</td>
                  </tr>
                )
              })}
            </tbody>
          </table>
        </div>
      </Card>

      <div className="grid gap-6 lg:grid-cols-[1fr_380px]">
        {note ? <Attachments entityType="CreditNote" entityId={note.id} canEdit={can('sales.invoices.manage') && status !== 3} /> : <div />}
        <Card title="Totals">
          {shown ? (
            <dl className="space-y-1.5 text-sm">
              <Row label="Taxable value" value={shown.taxableTotal} strong />
              {Object.entries(Object.groupBy(shown.taxLines.filter((t) => t.kind === 1), (t) => t.code)).map(([code, rows]) => (
                <Row key={code} label={`${code} @ ${rows![0].rate}%`} value={rows!.reduce((s, r) => s + r.amount, 0)} />
              ))}
              <Row label="Credit note total" value={shown.grossTotal} strong />
              {shown.taxLines.filter((t) => t.kind === 2).map((t) => <Row key={t.code} label={`Less ${t.code} @ ${t.rate}%`} value={-t.amount} />)}
              <Row label="Reduces outstanding by" value={shown.netTotal} strong />
            </dl>
          ) : <p className="text-sm text-slate-500">Totals and taxes are calculated when you save.</p>}
        </Card>
      </div>

      <Modal title="Cancel credit note" open={dialog} onClose={() => setDialog(false)}>
        <div className="space-y-4">
          {status === 2 && <p className="text-sm text-slate-600">The invoice's outstanding amount goes back up by ₹{money(note!.netTotal)}. The number stays used.</p>}
          <Field label="Reason"><Input autoFocus value={cancelReason} onChange={(e) => setCancelReason(e.target.value)} /></Field>
          {save.problem && !save.problem.errors && <Alert>{save.problem.title}</Alert>}
          <div className="flex justify-end">
            <Button disabled={!cancelReason.trim() || save.isPending} onClick={() => save.mutate('cancel')}>Cancel credit note</Button>
          </div>
        </div>
      </Modal>
    </div>
  )
}

function Row({ label, value, strong }: { label: string; value: number; strong?: boolean }) {
  return (
    <div className={`flex justify-between gap-4 ${strong ? 'border-t border-slate-100 pt-1.5 font-semibold text-slate-900' : 'text-slate-600'}`}>
      <dt>{label}</dt>
      <dd className="tabular-nums">{value < 0 ? `− ${money(-value)}` : money(value)}</dd>
    </div>
  )
}
