import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom'
import { api, json } from '../../lib/api'
import { useAccess } from '../../lib/access'
import { useSave } from '../../lib/useSave'
import { useList } from '../../lib/options'
import { date, money, today } from '../../lib/format'
import { DocumentStatus } from '../../components/DocumentStatus'
import { Attachments } from '../../components/Attachments'
import { Alert, Button, Card, DialogFooter, Field, Input, Modal, PageHeader, PageState, Select, SettlementStrip, TotalRow, fieldErrors } from '../../components/ui'
import { paymentModes, receiptStatuses, type Receipt, type Receivable } from './salesTypes'

export function ReceiptPage() {
  const { id } = useParams()
  const receipt = useQuery({ queryKey: ['/receipts', id], queryFn: () => api<Receipt>(`/receipts/${id}`), enabled: !!id })
  if (!id) return <NewReceipt />
  if (!receipt.data) return <PageState error={receipt.isError && 'This receipt could not be loaded.'} />
  return <ReceiptDetail key={receipt.data.rowVersion} receipt={receipt.data} />
}

/** Open invoices of the customer with an amount box each; amounts fill oldest first by default. */
function AllocationTable({ customerId, companyId, amounts, setAmounts, available }: {
  customerId: string; companyId: string; amounts: Record<string, number>; setAmounts: (a: Record<string, number>) => void; available: number
}) {
  const open = useQuery({
    queryKey: ['/receivables', customerId, companyId], enabled: !!customerId && !!companyId,
    queryFn: () => api<Receivable[]>(`/receivables?customerId=${customerId}&companyId=${companyId}`),
  })
  const allocated = Object.values(amounts).reduce((s, v) => s + (v || 0), 0)

  function autoFill() {
    let left = available
    const next: Record<string, number> = {}
    for (const r of open.data ?? []) {
      if (left <= 0) break
      next[r.invoiceId] = Math.min(left, r.outstanding)
      left = Math.round((left - next[r.invoiceId]) * 100) / 100
    }
    setAmounts(next)
  }

  if (!customerId || !companyId) return <p className="text-sm text-muted">Pick the company and customer to see their open invoices.</p>
  if (!open.data?.length) return <p className="text-sm text-muted">{open.isLoading ? 'Loading…' : 'No open invoices. The whole amount stays as an advance.'}</p>
  return (
    <div className="space-y-3">
      <div className="flex items-center justify-between text-sm">
        <span>Allocated ₹{money(allocated)} · unallocated (advance) ₹{money(Math.max(0, available - allocated))}</span>
        <Button type="button" variant="secondary" onClick={autoFill}>Fill oldest first</Button>
      </div>
      <div className="relative -mx-5 overflow-x-auto first:-mt-5 last:-mb-5">
        <table className="w-full text-left text-sm">
          <thead className="table-head">
            <tr><th className="px-5 py-2 font-medium">Invoice</th><th className="px-3 py-2 font-medium">Due</th><th className="px-3 py-2 text-right font-medium">Outstanding</th><th className="px-5 py-2 text-right font-medium">Allocate</th></tr>
          </thead>
          <tbody className="divide-y divide-rule">
            {open.data.map((r) => (
              <tr key={r.invoiceId}>
                <td className="px-5 py-2"><Link className="link" to={`/sales/invoices/${r.invoiceId}`}>{r.invoiceNo}</Link> <span className="text-muted">{date(r.invoiceDate)}</span></td>
                <td className={`px-3 py-2 whitespace-nowrap ${r.daysOverdue > 0 ? 'text-bad' : ''}`}>{date(r.dueDate)}{r.daysOverdue > 0 && `, ${r.daysOverdue} days overdue`}</td>
                <td className="px-3 py-2 text-right">{money(r.outstanding)}</td>
                <td className="px-5 py-2 text-right">
                  <Input aria-label={`Allocate to ${r.invoiceNo}`} className="ml-auto w-32 text-right" type="number" step="any" min="0" max={r.outstanding}
                    value={amounts[r.invoiceId] ?? ''} onChange={(e) => setAmounts({ ...amounts, [r.invoiceId]: e.target.value === '' ? 0 : Number(e.target.value) })} />
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </div>
  )
}

function NewReceipt() {
  const navigate = useNavigate()
  const [params] = useSearchParams()
  const companies = useList('/companies')
  const customers = useList('/customers')
  const [form, setForm] = useState({
    receiptDate: today(), companyId: params.get('companyId') ?? '', customerId: params.get('customerId') ?? '', mode: 2,
    instrumentNo: null as string | null, instrumentDate: null as string | null, bankName: null as string | null, amount: null as number | null, remarks: null as string | null,
  })
  const [amounts, setAmounts] = useState<Record<string, number>>({})
  const companyId = form.companyId || (companies.length === 1 ? companies[0].id : '')
  const save = useSave(() => api<Receipt>('/receipts', json({
    ...form, companyId, amount: form.amount ?? 0,
    allocations: Object.entries(amounts).filter(([, v]) => v > 0).map(([invoiceId, amount]) => ({ invoiceId, amount })),
  })), [['/receipts'], ['/invoices'], ['/receivables']], (r) => navigate(`/sales/receipts/${r.id}`, { replace: true }))
  const err = (name: string) => fieldErrors(save.problem?.errors, name)

  function submit(e: FormEvent) {
    e.preventDefault()
    save.mutate(undefined)
  }

  return (
    <form onSubmit={submit} className="space-y-6">
      <PageHeader sticky back={{ to: '/sales/receipts', label: 'Receipts' }} title="Record receipt" actions={<>
        <Button type="submit" disabled={save.isPending}>Save receipt</Button>
      </>} />
      {save.problem && !save.problem.errors && <Alert>{save.problem.title}</Alert>}
      <Card title="Payment">
        <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
          <Field label="Company" error={err('companyId')}>
            <Select required value={companyId} onChange={(e) => { setForm({ ...form, companyId: e.target.value }); setAmounts({}) }}>
              <option value="">Select…</option>
              {companies.map((c) => <option key={c.id} value={c.id}>{c.code} · {c.legalName}</option>)}
            </Select>
          </Field>
          <Field label="Customer" error={err('customerId')}>
            <Select required value={form.customerId} onChange={(e) => { setForm({ ...form, customerId: e.target.value }); setAmounts({}) }}>
              <option value="">Select…</option>
              {customers.map((c) => <option key={c.id} value={c.id}>{c.code} · {c.legalName}</option>)}
            </Select>
          </Field>
          <Field label="Date" error={err('receiptDate')}><Input type="date" required value={form.receiptDate} onChange={(e) => setForm({ ...form, receiptDate: e.target.value })} /></Field>
          <Field label="Amount received" error={err('amount')}>
            <Input type="number" step="any" min="0" required value={form.amount ?? ''} onChange={(e) => setForm({ ...form, amount: e.target.value === '' ? null : Number(e.target.value) })} />
          </Field>
          <Field label="Mode" error={err('mode')}>
            <Select value={form.mode} onChange={(e) => setForm({ ...form, mode: Number(e.target.value) })}>
              {paymentModes.map((m, i) => i > 0 && <option key={i} value={i}>{m}</option>)}
            </Select>
          </Field>
          <Field label={form.mode === 3 ? 'Cheque number' : 'Reference / UTR'} error={err('instrumentNo')}><Input value={form.instrumentNo ?? ''} onChange={(e) => setForm({ ...form, instrumentNo: e.target.value || null })} /></Field>
          {form.mode === 3 && <Field label="Cheque date"><Input type="date" value={form.instrumentDate ?? ''} onChange={(e) => setForm({ ...form, instrumentDate: e.target.value || null })} /></Field>}
          {[2, 3].includes(form.mode) && <Field label="Bank"><Input value={form.bankName ?? ''} onChange={(e) => setForm({ ...form, bankName: e.target.value || null })} /></Field>}
          <Field label="Remarks" className="sm:col-span-2"><Input value={form.remarks ?? ''} onChange={(e) => setForm({ ...form, remarks: e.target.value || null })} /></Field>
        </div>
      </Card>
      <Card title="Apply to invoices">
        {err('allocations') && <div className="mb-3"><Alert>{err('allocations')!.join(' ')}</Alert></div>}
        <AllocationTable customerId={form.customerId} companyId={companyId} amounts={amounts} setAmounts={setAmounts} available={form.amount ?? 0} />
      </Card>
    </form>
  )
}

function ReceiptDetail({ receipt }: { receipt: Receipt }) {
  const navigate = useNavigate()
  const { can } = useAccess()
  const queryClient = useQueryClient()
  const manage = can('sales.receipts.manage') && receipt.status === 1
  const [amounts, setAmounts] = useState<Record<string, number>>({})
  const [dialog, setDialog] = useState<{ kind: 'cancel' } | { kind: 'reverse'; allocationId: string } | null>(null)
  const [reason, setReason] = useState('')
  const refresh = [['/receipts'], ['/invoices'], ['/receivables']]
  const done = (r: Receipt) => { setDialog(null); setAmounts({}); queryClient.setQueryData(['/receipts', r.id], r) }
  const allocate = useSave(() => api<Receipt>(`/receipts/${receipt.id}/allocate`, json({
    allocations: Object.entries(amounts).filter(([, v]) => v > 0).map(([invoiceId, amount]) => ({ invoiceId, amount })), rowVersion: receipt.rowVersion,
  })), refresh, done)
  const act = useSave(() => api<Receipt>(dialog?.kind === 'reverse' ? `/receipts/${receipt.id}/allocations/${dialog.allocationId}/reverse` : `/receipts/${receipt.id}/cancel`,
    json({ remarks: reason, rowVersion: receipt.rowVersion })), refresh, done)

  return (
    <div className="space-y-6">
      <PageHeader sticky back={{ to: '/sales/receipts', label: 'Receipts' }} title={receipt.receiptNo} status={<><DocumentStatus status={receipt.status} labels={receiptStatuses} /></>} actions={<>
        <Button type="button" variant="secondary" icon="print" onClick={() => navigate(`/sales/receipts/${receipt.id}/print`)}>Print / PDF</Button>
        {manage && <Button variant="ghost" onClick={() => { setReason(''); setDialog({ kind: 'cancel' }) }}>Cancel receipt…</Button>}
      </>} />
      {receipt.status === 2 && <Alert>Cancelled: {receipt.cancelReason}</Alert>}
      <div className="grid gap-6 xl:grid-cols-[minmax(0,1fr)_22rem] xl:items-start">
      <Card title="Payment">
        <dl className="grid gap-4 text-sm sm:grid-cols-2 [&_dd]:mt-0.5 [&_dd]:font-medium">
          <div><dt className="text-muted">Customer</dt><dd className="font-medium">{receipt.customerName}</dd></div>
          <div><dt className="text-muted">Date</dt><dd>{date(receipt.receiptDate)}</dd></div>
          <div><dt className="text-muted">Mode</dt><dd>{[paymentModes[receipt.mode], receipt.instrumentNo, receipt.bankName].filter(Boolean).join(' · ')}</dd></div>
          {receipt.remarks && <div className="sm:col-span-2"><dt className="text-muted">Remarks</dt><dd>{receipt.remarks}</dd></div>}
        </dl>
      </Card>
      <Card title="Amount">
        {receipt.status === 1 && <div className="mb-4"><SettlementStrip label="Receipt" segments={[{ label: 'Allocated', value: receipt.allocatedAmount, fill: 'bg-fill-good' }, { label: 'Unallocated', value: receipt.unallocated, fill: 'bg-fill-calm' }]} /></div>}
        <dl className="space-y-1.5 text-sm">
          <TotalRow label="Received" value={`₹${money(receipt.amount)}`} />
          <TotalRow label="Allocated to invoices" value={`₹${money(receipt.allocatedAmount)}`} />
          <TotalRow label="Unallocated (advance)" value={`₹${money(receipt.unallocated)}`} strong />
        </dl>
      </Card>
      </div>
      <Card title="Allocations">
        {receipt.allocations.length ? (
          <ul className="divide-y divide-rule text-sm">
            {receipt.allocations.map((a) => (
              <li key={a.id} className="flex items-center justify-between gap-3 py-2">
                <span className={a.isReversed ? 'text-muted line-through' : ''}>
                  <Link className="link" to={`/sales/invoices/${a.invoiceId}`}>{a.invoiceNo}</Link><span className="ml-3 text-muted">{date(a.allocatedOn)}</span><span className="ml-3 font-medium tabular-nums">₹{money(a.amount)}</span>
                </span>
                {a.isReversed ? <span className="text-xs text-muted">Reversed</span>
                  : manage && <Button variant="ghost" onClick={() => { setReason(''); setDialog({ kind: 'reverse', allocationId: a.id }) }}>Reverse…</Button>}
              </li>
            ))}
          </ul>
        ) : <p className="text-sm text-muted">Not allocated to any invoice yet.</p>}
      </Card>
      {manage && receipt.unallocated > 0 && (
        <Card title="Allocate the advance" actions={<Button disabled={allocate.isPending} onClick={() => allocate.mutate(undefined)}>Allocate</Button>}>
          {allocate.problem && <div className="mb-3"><Alert>{allocate.problem.title}</Alert></div>}
          <AllocationTable customerId={receipt.customerId} companyId={receipt.companyId} amounts={amounts} setAmounts={setAmounts} available={receipt.unallocated} />
        </Card>
      )}
      <Attachments entityType="Receipt" entityId={receipt.id} canEdit={manage} />
      <Modal title={dialog?.kind === 'reverse' ? 'Reverse allocation' : 'Cancel receipt'} open={dialog !== null} onClose={() => setDialog(null)}>
        <div className="space-y-4">
          <p className="text-sm text-ink-2">{dialog?.kind === 'reverse' ? 'The invoice becomes outstanding again; the allocation stays in the history as reversed.' : 'All allocations are reversed and the receipt stays in the register as cancelled.'}</p>
          <Field label="Reason"><Input autoFocus value={reason} onChange={(e) => setReason(e.target.value)} /></Field>
          {act.problem && <Alert>{act.problem.title}</Alert>}
          <DialogFooter><Button variant="danger" disabled={!reason.trim() || act.isPending} onClick={() => act.mutate(undefined)}>{dialog?.kind === 'reverse' ? 'Reverse allocation' : 'Cancel receipt'}</Button></DialogFooter>
        </div>
      </Modal>
    </div>
  )
}
