import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { useNavigate, useParams, useSearchParams } from 'react-router-dom'
import { api, json } from '../../lib/api'
import { useAccess } from '../../lib/access'
import { useSave } from '../../lib/useSave'
import { date, money, today } from '../../lib/format'
import { DocumentStatus } from '../../components/DocumentStatus'
import { Attachments } from '../../components/Attachments'
import { ActionMenu, Alert, Button, Card, DialogFooter, Field, Input, Modal, PageHeader, PageState } from '../../components/ui'
import { MoneyRow } from '../../components/MoneyRow'
import { creditNoteStatuses, type CreditNote, type Invoice } from './salesTypes'

export function CreditNotePage() {
  const { id } = useParams()
  const [params] = useSearchParams()
  const note = useQuery({ queryKey: ['/credit-notes', id], queryFn: () => api<CreditNote>(`/credit-notes/${id}`), enabled: !!id })
  const invoiceId = note.data?.invoiceId ?? params.get('invoiceId')
  const invoice = useQuery({ queryKey: ['/invoices', invoiceId], queryFn: () => api<Invoice>(`/invoices/${invoiceId}`), enabled: !!invoiceId })
  if (!invoiceId && !id) return <Alert>Open a posted invoice and choose Credit note.</Alert>
  if ((id && !note.data) || !invoice.data) return <PageState error={(note.isError || invoice.isError) && 'This credit note could not be loaded.'} />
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
      <PageHeader sticky back={{ to: `/sales/invoices/${invoice.id}`, label: `Invoice ${invoice.invoiceNo}` }} title={note?.creditNoteNo ?? (note ? 'Draft credit note' : 'New credit note')} status={<>{note && <DocumentStatus status={status} labels={creditNoteStatuses} />}</>} subtitle={<>{invoice.customerName}. Invoice dated {date(invoice.invoiceDate)}, ₹{money(invoice.outstanding)} outstanding.</>} actions={<>
        {editable && <Button variant="secondary" disabled={save.isPending} onClick={() => save.mutate(null)}>Save draft</Button>}
        {editable && note && can('sales.invoices.approve') && <Button disabled={save.isPending} onClick={() => save.mutate('post')}>Post credit note</Button>}
        {note && status >= 2 && <Button type="button" variant="secondary" icon="print" onClick={() => navigate(`/sales/credit-notes/${note.id}/print`)}>Print / PDF</Button>}
        <ActionMenu items={[
          note && status !== 3 && !(status === 1 && !note.creditNoteNo) && (can('sales.invoices.manage') || can('sales.invoices.cancel')) && { label: 'Cancel credit note…', danger: true, onSelect: () => { setCancelReason(''); setDialog(true) } },
          note && status === 1 && editable && { label: 'Delete draft', danger: true, disabled: remove.isPending, onSelect: () => remove.mutate(undefined) },
        ]} />
      </>} />

      {save.problem && !save.problem.errors && <Alert>{save.problem.title}</Alert>}
      {errors.length > 0 && <Alert>{errors.map(([, v]) => v.join(' ')).join(' ')}</Alert>}
      {status === 3 && <Alert>Cancelled: {note?.cancelReason}</Alert>}
      {editable && note && !can('sales.invoices.approve') && <p className="text-sm text-muted">Someone with invoice approval rights posts this credit note.</p>}

      <div className="grid gap-6 xl:grid-cols-[minmax(0,1fr)_22rem] xl:items-start">
        <Card title="Details">
          <fieldset disabled={!editable} className="grid gap-4 sm:grid-cols-[200px_1fr]">
            <Field label="Date"><Input type="date" required value={creditNoteDate} onChange={(e) => setDate(e.target.value)} /></Field>
            <Field label="Reason (printed on the credit note)"><Input required maxLength={500} value={reason} onChange={(e) => setReason(e.target.value)} placeholder="e.g. 2 units returned damaged" /></Field>
          </fieldset>
        </Card>
        <Card title="Totals">
          {shown ? (
            <dl className="space-y-1.5 text-sm">
              <MoneyRow label="Taxable value" value={shown.taxableTotal} strong />
              {Object.entries(Object.groupBy(shown.taxLines.filter((t) => t.kind === 1), (t) => t.code)).map(([code, rows]) => (
                <MoneyRow key={code} label={`${code} @ ${rows![0].rate}%`} value={rows!.reduce((s, r) => s + r.amount, 0)} />
              ))}
              <MoneyRow label="Credit note total" value={shown.grossTotal} strong />
              {shown.taxLines.filter((t) => t.kind === 2).map((t) => <MoneyRow key={t.code} label={`Less ${t.code} @ ${t.rate}%`} value={-t.amount} />)}
              <MoneyRow label="Reduces outstanding by" value={shown.netTotal} strong />
            </dl>
          ) : <p className="text-sm text-muted">Totals and taxes are calculated when you save.</p>}
        </Card>
      </div>

      <Card title="Lines to credit">
        <p className="mb-3 text-sm text-muted">Enter a quantity to credit part of a line at the invoiced rate, or an amount (before tax) for a price correction. GST is reversed at the rates on the invoice.</p>
        <fieldset disabled={!editable} className="relative -mx-5 min-w-0 overflow-x-auto first:-mt-5 last:-mb-5">
          <table className="min-w-full text-sm">
            <thead className="table-head">
              <tr>
                <th className="px-5 py-2">Invoice line</th>
                <th className="px-3 py-2 text-right">Qty invoiced</th>
                <th className="px-3 py-2 text-right">Taxable</th>
                <th className="px-3 py-2">Qty to credit</th>
                <th className="px-3 py-2">or amount</th>
                <th className="px-3 py-2 pr-5 text-right">Credited</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-rule">
              {invoice.lines.map((l) => {
                const credited = shown?.lines.find((x) => x.invoiceLineNo === l.lineNo)
                const input = inputs[l.lineNo!]
                const set = (patch: Partial<LineInput>) => setInputs({ ...inputs, [l.lineNo!]: { ...input, ...patch } })
                return (
                  <tr key={l.lineNo}>
                    <td className="px-5 py-2">{l.lineNo}. {l.description}{l.hsnSac && <span className="text-xs text-muted"> · {l.hsnSac}</span>}</td>
                    <td className="px-3 py-2 text-right tabular-nums">{l.quantity}</td>
                    <td className="px-3 py-2 text-right tabular-nums">{money(l.taxableAmount ?? 0)}</td>
                    <td className="px-3 py-2"><Input aria-label={`Line ${l.lineNo} quantity to credit`} className="w-24" type="number" step="any" min="0" max={l.quantity ?? undefined} value={input?.quantity ?? ''} onChange={(e) => set({ quantity: e.target.value })} /></td>
                    <td className="px-3 py-2"><Input aria-label={`Line ${l.lineNo} amount to credit`} className="w-28" type="number" step="any" min="0" value={input?.amount ?? ''} onChange={(e) => set({ amount: e.target.value })} /></td>
                    <td className="px-3 py-2 pr-5 text-right tabular-nums">{credited ? money(credited.lineTotal) : '–'}</td>
                  </tr>
                )
              })}
            </tbody>
          </table>
        </fieldset>
      </Card>

      {note && <Attachments entityType="CreditNote" entityId={note.id} canEdit={can('sales.invoices.manage') && status !== 3} />}

      <Modal title="Cancel credit note" open={dialog} onClose={() => setDialog(false)}>
        <div className="space-y-4">
          {status === 2 && <p className="text-sm text-ink-2">The invoice's outstanding amount goes back up by ₹{money(note!.netTotal)}. The number stays used.</p>}
          <Field label="Reason"><Input autoFocus value={cancelReason} onChange={(e) => setCancelReason(e.target.value)} /></Field>
          {save.problem && !save.problem.errors && <Alert>{save.problem.title}</Alert>}
          <DialogFooter>
            <Button variant="danger" disabled={!cancelReason.trim() || save.isPending} onClick={() => save.mutate('cancel')}>Cancel credit note</Button>
          </DialogFooter>
        </div>
      </Modal>
    </div>
  )
}
