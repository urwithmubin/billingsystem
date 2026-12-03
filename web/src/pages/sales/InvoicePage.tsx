import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useRef, useState, type FormEvent } from 'react'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { api, json } from '../../lib/api'
import type { Paged } from '../../lib/types'
import { useAccess } from '../../lib/access'
import { useSave } from '../../lib/useSave'
import { useList } from '../../lib/options'
import { date, money, today } from '../../lib/format'
import { DocumentStatus } from '../../components/DocumentStatus'
import { Attachments } from '../../components/Attachments'
import { ApprovalHistory } from '../../components/ApprovalHistory'
import { Alert, Button, Card, Field, Input, Modal, Select, fieldErrors } from '../../components/ui'
import { MakeRecurringDialog } from './RecurringInvoicesPage'
import { creditNoteStatuses, invoiceStatuses, type CustomerOrder, type Invoice, type InvoiceLine } from './salesTypes'

const emptyLine = (): InvoiceLine => ({ itemKind: 2, materialId: null, serviceId: null, brandId: null, description: null, uomId: null, quantity: 1, rate: null, discountPercent: null, taxCategoryId: null })

export function InvoicePage() {
  const { id } = useParams()
  const invoice = useQuery({ queryKey: ['/invoices', id], queryFn: () => api<Invoice>(`/invoices/${id}`), enabled: !!id })
  if (id && !invoice.data) return <p className="text-sm text-slate-500">{invoice.isError ? 'This invoice could not be loaded.' : 'Loading…'}</p>
  return <Editor key={invoice.data?.rowVersion ?? 'new'} invoice={invoice.data ?? null} />
}

type Header = {
  companyId: string; branchId: string | null; customerId: string; customerOrderId: string | null; projectId: string | null
  invoiceDate: string; dueDate: string | null; placeOfSupply: string | null; remarks: string | null; terms: string | null
}

function Editor({ invoice }: { invoice: Invoice | null }) {
  const { can } = useAccess()
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const companies = useList('/companies')
  const customers = useList('/customers')
  const projects = useList('/projects')
  const materials = useList('/materials')
  const services = useList('/services')
  const uoms = useList('/uoms')
  const taxCategories = useList('/tax-categories')
  const deductions = useList('/tax-deductions')

  const [header, setHeader] = useState<Header>(() => ({
    companyId: invoice?.companyId ?? '', branchId: invoice?.branchId ?? null, customerId: invoice?.customerId ?? '',
    customerOrderId: invoice?.customerOrderId ?? null, projectId: invoice?.projectId ?? null, invoiceDate: invoice?.invoiceDate ?? today(),
    dueDate: invoice?.dueDate ?? null, placeOfSupply: invoice?.placeOfSupply ?? null, remarks: invoice?.remarks ?? null, terms: invoice?.terms ?? null,
  }))
  const [lines, setLines] = useState<InvoiceLine[]>(() => invoice?.lines.length ? invoice.lines : [emptyLine()])
  const [deductionIds, setDeductionIds] = useState<string[] | null>(() => invoice ? invoice.taxLines.filter((t) => t.kind === 2).map((t) => t.taxId) : null)
  const [dialog, setDialog] = useState<'cancel' | 'return' | null>(null)
  const [recurring, setRecurring] = useState(false)
  const [reason, setReason] = useState('')

  const companyId = header.companyId || (companies.length === 1 ? companies[0].id : '')
  const branches = useQuery({
    queryKey: ['branches', companyId], enabled: !!companyId, retry: false,
    queryFn: () => api<{ id: string; code: string; name: string }[] | Paged<{ id: string; code: string; name: string }>>(`/companies/${companyId}/branches`),
  }).data
  const branchList = Array.isArray(branches) ? branches : branches?.items ?? []
  const branchId = header.branchId ?? (!invoice && branchList.length === 1 ? branchList[0].id : null)
  const orders = useQuery({
    queryKey: ['/customer-orders', 'active', header.customerId], enabled: !!header.customerId,
    queryFn: () => api<Paged<CustomerOrder>>(`/customer-orders?customerId=${header.customerId}&status=2&pageSize=100`),
  }).data?.items ?? []
  const selectedOrder = orders.find((o) => o.id === header.customerOrderId)

  const status = invoice?.status ?? 1
  const editable = status === 1 && can('sales.invoices.manage')
  const latest = useRef<Invoice | null>(invoice)
  const save = useSave(async (then: string | null) => {
    const current = latest.current
    let saved = current && (current.status !== 1 || !editable)
      ? current
      : await api<Invoice>(current ? `/invoices/${current.id}` : '/invoices', json({
        ...header, companyId, branchId, lines: lines.filter((l) => l.materialId || l.serviceId), deductionIds, rowVersion: current?.rowVersion,
      }, current ? 'PUT' : 'POST'))
    latest.current = saved
    if (then) saved = await api<Invoice>(`/invoices/${saved.id}/${then}`, json({ remarks: reason || null, rowVersion: saved.rowVersion }))
    latest.current = saved
    return saved
  }, [['/invoices'], ['/customer-orders'], ['approvals']], (saved) => {
    setDialog(null)
    queryClient.setQueryData(['/invoices', saved.id], saved)
    if (!invoice) navigate(`/sales/invoices/${saved.id}`, { replace: true })
  })
  const remove = useSave(() => api(`/invoices/${invoice!.id}`, { method: 'DELETE' }), [['/invoices']], () => navigate('/sales/invoices'))

  const err = (name: string) => fieldErrors(save.problem?.errors, name)
  const setLine = (i: number, patch: Partial<InvoiceLine>) => setLines(lines.map((l, j) => (j === i ? { ...l, ...patch } : l)))
  const lineErrors = Object.entries(save.problem?.errors ?? {}).filter(([k]) => k.toLowerCase().startsWith('lines'))
  const otherErrors = Object.entries(save.problem?.errors ?? {}).filter(([k]) => !k.toLowerCase().startsWith('lines') && !['companyid', 'customerid', 'customerorderid', 'projectid', 'invoicedate', 'duedate', 'branchid'].includes(k.toLowerCase()))
  const saved = invoice && latest.current ? latest.current : invoice

  function submit(e: FormEvent) {
    e.preventDefault()
    save.mutate(null)
  }

  return (
    <form onSubmit={submit} className="space-y-6">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div>
          <Link to="/sales/invoices" className="text-sm text-brand-700 hover:underline">← Invoices</Link>
          <h1 className="mt-1 flex flex-wrap items-center gap-3 text-2xl font-semibold text-slate-900">
            {invoice?.invoiceNo ?? (invoice ? 'Draft invoice' : 'New invoice')}
            {invoice && <DocumentStatus status={status} labels={invoiceStatuses} />}
            {status === 2 && invoice?.pendingApprovalLevel && <span className="text-sm font-normal text-slate-500">level {invoice.pendingApprovalLevel}</span>}
          </h1>
        </div>
        <div className="flex flex-wrap gap-2">
          {editable && <Button type="submit" variant="secondary" disabled={save.isPending}>Save draft</Button>}
          {editable && <Button type="button" disabled={save.isPending} onClick={() => save.mutate('submit')}>Submit for approval</Button>}
          {status === 2 && (can('sales.invoices.approve') || can('sales.invoices.manage')) && (
            <>
              <Button type="button" variant="secondary" onClick={() => { setReason(''); setDialog('return') }}>Return…</Button>
              <Button type="button" disabled={save.isPending} onClick={() => save.mutate('approve')}>Approve</Button>
            </>
          )}
          {status === 3 && can('sales.invoices.approve') && <Button type="button" disabled={save.isPending} onClick={() => save.mutate('post')}>Post invoice</Button>}
          {invoice && status >= 3 && status !== 7 && <Button type="button" variant="secondary" onClick={() => navigate(`/sales/invoices/${invoice.id}/print`)}>Print / PDF</Button>}
          {invoice && (status === 4 || status === 5) && can('sales.receipts.manage') && (
            <Button type="button" variant="secondary" onClick={() => navigate(`/sales/receipts/new?customerId=${invoice.customerId}&companyId=${invoice.companyId}&invoiceId=${invoice.id}`)}>Record receipt</Button>
          )}
          {invoice && (status === 4 || status === 5) && can('sales.invoices.manage') && (
            <Button type="button" variant="secondary" onClick={() => navigate(`/sales/credit-notes/new?invoiceId=${invoice.id}`)}>Credit note</Button>
          )}
          {invoice && status !== 7 && !(status === 1 && !invoice.invoiceNo) && (can('sales.invoices.manage') || can('sales.invoices.cancel')) && (
            <Button type="button" variant="ghost" onClick={() => { setReason(''); setDialog('cancel') }}>Cancel…</Button>
          )}
          {invoice && status !== 7 && can('sales.invoices.manage') && <Button type="button" variant="secondary" onClick={() => setRecurring(true)}>Make recurring</Button>}
          {invoice && status === 1 && !invoice.invoiceNo && editable && <Button type="button" variant="ghost" onClick={() => remove.mutate(undefined)}>Delete draft</Button>}
        </div>
      </div>

      {save.problem && !save.problem.errors && <Alert>{save.problem.title}</Alert>}
      {otherErrors.length > 0 && <Alert>{otherErrors.map(([, v]) => v.join(' ')).join(' ')}</Alert>}
      {status === 7 && <Alert>Cancelled: {invoice?.cancelReason}</Alert>}

      <Card title="Bill to">
        <fieldset disabled={!editable} className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
          <Field label="Company" error={err('companyId')}>
            <Select required value={companyId} onChange={(e) => setHeader({ ...header, companyId: e.target.value, branchId: null, projectId: null })}>
              <option value="">Select…</option>
              {companies.map((c) => <option key={c.id} value={c.id}>{c.code} · {c.legalName}</option>)}
            </Select>
          </Field>
          <Field label="Branch" error={err('branchId')} hint="Sets the number series and supplier state">
            <Select value={branchId ?? ''} onChange={(e) => setHeader({ ...header, branchId: e.target.value || null })}>
              <option value="">–</option>
              {branchList.map((b) => <option key={b.id} value={b.id}>{b.code} · {b.name}</option>)}
            </Select>
          </Field>
          <Field label="Customer" error={err('customerId')}>
            <Select required value={header.customerId} onChange={(e) => setHeader({ ...header, customerId: e.target.value, customerOrderId: null })}>
              <option value="">Select…</option>
              {customers.map((c) => <option key={c.id} value={c.id}>{c.code} · {c.legalName}</option>)}
            </Select>
          </Field>
          <Field label="PO / work order" error={err('customerOrderId')}
            hint={selectedOrder ? `₹${money(selectedOrder.remainingValue)} of ₹${money(selectedOrder.approvedValue)} left to bill` : undefined}>
            <Select value={header.customerOrderId ?? ''} onChange={(e) => {
              const order = orders.find((o) => o.id === e.target.value)
              setHeader({ ...header, customerOrderId: e.target.value || null, projectId: order?.projectId ?? header.projectId })
            }}>
              <option value="">{invoice?.customerOrderNo && !orders.length ? invoice.customerOrderNo : '–'}</option>
              {orders.map((o) => <option key={o.id} value={o.id}>{o.orderNo} · {o.customerReference}</option>)}
            </Select>
          </Field>
          <Field label="Project" error={err('projectId')}>
            <Select value={header.projectId ?? ''} onChange={(e) => setHeader({ ...header, projectId: e.target.value || null })}>
              <option value="">–</option>
              {projects.filter((p) => !companyId || p.companyId === companyId).map((p) => <option key={p.id} value={p.id}>{p.code} · {p.name}</option>)}
            </Select>
          </Field>
          <Field label="Invoice date" error={err('invoiceDate')}>
            <Input type="date" required value={header.invoiceDate} onChange={(e) => setHeader({ ...header, invoiceDate: e.target.value })} />
          </Field>
          <Field label="Due date" error={err('dueDate')} hint="Blank uses the customer's payment terms">
            <Input type="date" value={header.dueDate ?? ''} onChange={(e) => setHeader({ ...header, dueDate: e.target.value || null })} />
          </Field>
          <Field label="Place of supply (state)" error={err('placeOfSupply')} hint="Blank uses the billing state">
            <Input value={header.placeOfSupply ?? ''} onChange={(e) => setHeader({ ...header, placeOfSupply: e.target.value || null })} />
          </Field>
        </fieldset>
      </Card>

      <Card title="Lines">
        {lineErrors.length > 0 && <div className="mb-4"><Alert>{lineErrors.map(([k, v]) => `${k.replace(/^lines\[(\d+)\]\.?/i, (_, n) => `Line ${Number(n) + 1} `)}: ${v.join(' ')}`).join(' · ')}</Alert></div>}
        <fieldset disabled={!editable} className="-mx-5 min-w-0 overflow-x-auto">
          <table className="w-full min-w-[1050px] text-left text-sm">
            <thead className="bg-slate-50 text-xs tracking-wide text-slate-500 uppercase">
              <tr>
                <th className="px-3 py-2 pl-5 font-medium">Type</th>
                <th className="px-3 py-2 font-medium">Item and description</th>
                <th className="px-3 py-2 font-medium">Qty</th>
                <th className="px-3 py-2 font-medium">Unit</th>
                <th className="px-3 py-2 font-medium">Rate</th>
                <th className="px-3 py-2 font-medium">Disc %</th>
                <th className="px-3 py-2 font-medium">Tax</th>
                <th className="px-3 py-2 text-right font-medium">Taxable</th>
                <th className="px-3 py-2 pr-5 text-right font-medium">Total</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-slate-100 align-top">
              {lines.map((l, i) => {
                const items = l.itemKind === 1 ? materials.filter((m) => m.canSell) : services
                const itemId = l.itemKind === 1 ? l.materialId : l.serviceId
                return (
                  <tr key={i}>
                    <td className="px-3 py-2 pl-5">
                      <Select aria-label={`Line ${i + 1} type`} className="w-28" value={l.itemKind} onChange={(e) => setLine(i, { itemKind: Number(e.target.value) as 1 | 2, materialId: null, serviceId: null, uomId: null, taxCategoryId: null })}>
                        <option value={2}>Service</option>
                        <option value={1}>Material</option>
                      </Select>
                    </td>
                    <td className="space-y-1.5 px-3 py-2">
                      <Select aria-label={`Line ${i + 1} item`} className="min-w-56" value={itemId ?? ''} onChange={(e) => {
                        const item = items.find((x) => x.id === e.target.value)
                        setLine(i, {
                          materialId: l.itemKind === 1 ? e.target.value || null : null, serviceId: l.itemKind === 2 ? e.target.value || null : null,
                          uomId: (l.itemKind === 1 ? item?.baseUomId : item?.defaultUomId) ?? null, taxCategoryId: item?.taxCategoryId ?? null,
                          rate: l.rate ?? item?.standardRate ?? null, description: null,
                        })
                      }}>
                        <option value="">Select…</option>
                        {items.map((x) => <option key={x.id} value={x.id}>{x.code} · {x.name}</option>)}
                      </Select>
                      <Input aria-label={`Line ${i + 1} description`} placeholder="Description (defaults to the item name)" value={l.description ?? ''} onChange={(e) => setLine(i, { description: e.target.value || null })} />
                      {l.hsnSac && <div className="text-xs text-slate-500">{l.itemKind === 1 ? 'HSN' : 'SAC'} {l.hsnSac}</div>}
                    </td>
                    <td className="px-3 py-2"><Input aria-label={`Line ${i + 1} quantity`} className="w-20" type="number" step="any" min="0" value={l.quantity ?? ''} onChange={(e) => setLine(i, { quantity: e.target.value === '' ? null : Number(e.target.value) })} /></td>
                    <td className="px-3 py-2">
                      <Select aria-label={`Line ${i + 1} unit`} className="w-24" value={l.uomId ?? ''} onChange={(e) => setLine(i, { uomId: e.target.value || null })}>
                        <option value="">–</option>
                        {uoms.map((u) => <option key={u.id} value={u.id}>{u.code}</option>)}
                      </Select>
                    </td>
                    <td className="px-3 py-2"><Input aria-label={`Line ${i + 1} rate`} className="w-28" type="number" step="any" min="0" value={l.rate ?? ''} onChange={(e) => setLine(i, { rate: e.target.value === '' ? null : Number(e.target.value) })} /></td>
                    <td className="px-3 py-2"><Input aria-label={`Line ${i + 1} discount`} className="w-20" type="number" step="any" min="0" max="100" value={l.discountPercent ?? ''} onChange={(e) => setLine(i, { discountPercent: e.target.value === '' ? null : Number(e.target.value) })} /></td>
                    <td className="px-3 py-2">
                      <Select aria-label={`Line ${i + 1} tax`} className="w-32" value={l.taxCategoryId ?? ''} onChange={(e) => setLine(i, { taxCategoryId: e.target.value || null })}>
                        <option value="">No tax</option>
                        {taxCategories.map((t) => <option key={t.id} value={t.id}>{t.name}</option>)}
                      </Select>
                    </td>
                    <td className="px-3 py-2 text-right whitespace-nowrap">{l.taxableAmount != null ? money(l.taxableAmount) : '–'}</td>
                    <td className="px-3 py-2 pr-5 text-right whitespace-nowrap">
                      {l.lineTotal != null ? money(l.lineTotal) : '–'}
                      {editable && lines.length > 1 && <div><Button type="button" variant="ghost" aria-label={`Remove line ${i + 1}`} onClick={() => setLines(lines.filter((_, j) => j !== i))}>✕</Button></div>}
                    </td>
                  </tr>
                )
              })}
            </tbody>
          </table>
        </fieldset>
        {editable && <div className="mt-4"><Button type="button" variant="secondary" onClick={() => setLines([...lines, emptyLine()])}>Add line</Button></div>}
      </Card>

      <div className="grid gap-6 lg:grid-cols-[1fr_380px]">
        <Card title="Deductions and notes">
          <fieldset disabled={!editable} className="space-y-4">
            <div>
              <p className="mb-2 text-sm font-medium text-slate-700">Deductions withheld by the customer (TDS)</p>
              {deductionIds === null && !invoice && <p className="mb-2 text-xs text-slate-500">The customer's usual deduction is applied when you save.</p>}
              <div className="flex flex-wrap gap-x-5 gap-y-2">
                {deductions.map((d) => (
                  <label key={d.id} className="flex items-center gap-2 text-sm">
                    <input type="checkbox" checked={deductionIds?.includes(d.id) ?? false}
                      onChange={(e) => setDeductionIds(e.target.checked ? [...(deductionIds ?? []), d.id] : (deductionIds ?? []).filter((x) => x !== d.id))} />
                    {d.code}
                  </label>
                ))}
              </div>
            </div>
            <Field label="Remarks"><Input value={header.remarks ?? ''} onChange={(e) => setHeader({ ...header, remarks: e.target.value || null })} /></Field>
            <Field label="Terms printed on the invoice">
              <textarea className="min-h-20 w-full rounded-md border border-slate-300 px-3 py-2 text-sm" value={header.terms ?? ''} onChange={(e) => setHeader({ ...header, terms: e.target.value || null })} />
            </Field>
          </fieldset>
        </Card>
        <Card title="Totals">
          {saved ? (
            <dl className="space-y-1.5 text-sm">
              <Row label="Subtotal" value={saved.subtotal} />
              {saved.discountTotal > 0 && <Row label="Discount" value={-saved.discountTotal} />}
              <Row label="Taxable value" value={saved.taxableTotal} strong />
              {Object.entries(Object.groupBy(saved.taxLines.filter((t) => t.kind === 1), (t) => `${t.code}`)).map(([code, rows]) => (
                <Row key={code} label={`${code} @ ${rows![0].rate}%`} value={rows!.reduce((s, r) => s + r.amount, 0)} />
              ))}
              <Row label="Invoice total" value={saved.grossTotal} strong />
              {saved.taxLines.filter((t) => t.kind === 2).map((t) => <Row key={t.code} label={`Less ${t.code} @ ${t.rate}%`} value={-t.amount} />)}
              <Row label="Net receivable" value={saved.netTotal} strong />
              {saved.receivedAmount > 0 && <Row label="Received" value={-saved.receivedAmount} />}
              {saved.creditedAmount > 0 && <Row label="Credit notes" value={-saved.creditedAmount} />}
              {status >= 4 && status <= 6 && <Row label="Outstanding" value={saved.outstanding} strong />}
              <p className="pt-2 text-xs text-slate-500">{saved.supplyType === 1 ? 'Intra-state supply (CGST + SGST)' : 'Inter-state supply (IGST)'} · due {date(saved.dueDate)}</p>
            </dl>
          ) : <p className="text-sm text-slate-500">Totals and taxes are calculated when you save.</p>}
        </Card>
      </div>

      {invoice && invoice.allocations.length > 0 && (
        <Card title="Receipts">
          <ul className="divide-y divide-slate-100 text-sm">
            {invoice.allocations.map((a, i) => (
              <li key={i} className={`flex justify-between py-2 ${a.isReversed ? 'text-slate-400 line-through' : ''}`}>
                <Link className="text-brand-700 hover:underline" to={`/sales/receipts/${a.receiptId}`}>{a.receiptNo}</Link>
                <span>{date(a.allocatedOn)} · ₹{money(a.amount)}</span>
              </li>
            ))}
          </ul>
        </Card>
      )}

      {invoice && (invoice.creditNotes?.length ?? 0) > 0 && (
        <Card title="Credit notes">
          <ul className="divide-y divide-slate-100 text-sm">
            {invoice.creditNotes!.map((n) => (
              <li key={n.id} className={`flex items-center justify-between gap-3 py-2 ${n.status === 3 ? 'text-slate-400 line-through' : ''}`}>
                <Link className="text-brand-700 hover:underline" to={`/sales/credit-notes/${n.id}`}>{n.creditNoteNo ?? 'Draft credit note'}</Link>
                <span className="flex items-center gap-3">{date(n.creditNoteDate)} · ₹{money(n.netTotal)} <DocumentStatus status={n.status} labels={creditNoteStatuses} /></span>
              </li>
            ))}
          </ul>
        </Card>
      )}

      {invoice && <ApprovalHistory kind="Invoice" documentId={invoice.id} version={invoice.rowVersion} />}
      {invoice && <Attachments entityType="Invoice" entityId={invoice.id} canEdit={can('sales.invoices.manage') && status !== 7} />}

      {recurring && invoice && <MakeRecurringDialog invoiceId={invoice.id} customerName={invoice.customerName} onClose={() => setRecurring(false)} />}
      <Modal title={dialog === 'return' ? 'Return for correction' : 'Cancel invoice'} open={dialog !== null} onClose={() => setDialog(null)}>
        <div className="space-y-4">
          {dialog === 'cancel' && status >= 4 && <p className="text-sm text-slate-600">The number stays used and the invoice remains in the register as cancelled. Its value is released back to the PO.</p>}
          <Field label={dialog === 'return' ? 'What needs correcting?' : 'Reason'} error={err('remarks')}>
            <Input autoFocus value={reason} onChange={(e) => setReason(e.target.value)} />
          </Field>
          {save.problem && !save.problem.errors && <Alert>{save.problem.title}</Alert>}
          <div className="flex justify-end">
            <Button type="button" disabled={!reason.trim() || save.isPending} onClick={() => save.mutate(dialog === 'return' ? 'return' : 'cancel')}>
              {dialog === 'return' ? 'Return to draft' : 'Cancel invoice'}
            </Button>
          </div>
        </div>
      </Modal>
    </form>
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
