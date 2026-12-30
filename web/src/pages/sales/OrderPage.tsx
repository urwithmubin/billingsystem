import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { useNavigate, useParams, useSearchParams } from 'react-router-dom'
import { api } from '../../lib/api'
import { useAccess } from '../../lib/access'
import { today } from '../../lib/format'
import { DocumentStatus } from '../../components/DocumentStatus'
import { MoneyRow } from '../../components/MoneyRow'
import { Attachments } from '../../components/Attachments'
import { ActionMenu, Alert, Button, DialogFooter, Field, Input, Modal, Notice, PageHeader, PageState, Select, SettlementStrip } from '../../components/ui'
import { LinesCard, LinkedCard, NotesCard, PartyCard, SaveProblem, TotalsCard } from './SalesForm'
import { blankLine, copyLine, headerOf, linesBody, partyFields, useCompany, useSalesDocument } from './salesDocument'
import { challanStatuses, invoiceStatuses, orderStatuses, orderTypes, quoteStatuses, type CustomerOrder, type Quote, type SalesLine } from './salesTypes'

export function OrderPage() {
  const { id } = useParams()
  const [params] = useSearchParams()
  const quoteId = id ? null : params.get('quoteId')
  const order = useQuery({ queryKey: ['/customer-orders', id], queryFn: () => api<CustomerOrder>(`/customer-orders/${id}`), enabled: !!id })
  const quote = useQuery({ queryKey: ['/quotes', quoteId], queryFn: () => api<Quote>(`/quotes/${quoteId}`), enabled: !!quoteId })
  if (id && !order.data) return <PageState error={order.isError && 'This order could not be loaded.'} />
  if (quoteId && !quote.data) return <PageState error={quote.isError && 'The quote could not be loaded.'} />
  return <Editor key={order.data?.rowVersion ?? `new-${quoteId}`} order={order.data ?? null} quote={quote.data ?? null} />
}

const numberOf = (v: string) => (v === '' ? null : Number(v))

function Editor({ order, quote }: { order: CustomerOrder | null; quote: Quote | null }) {
  const { can } = useAccess()
  const navigate = useNavigate()
  const [cancelling, setCancelling] = useState(false)
  const [reason, setReason] = useState('')
  const [header, setHeader] = useState(() => headerOf(order ?? quote))
  const [own, setOwn] = useState(() => ({
    orderType: order?.orderType ?? 3 as 1 | 2 | 3, customerReference: order?.customerReference ?? quote?.referenceNo ?? '', orderDate: order?.orderDate ?? today(),
    expectedDelivery: order?.expectedDelivery ?? null, validFrom: order?.validFrom ?? null, validTo: order?.validTo ?? null,
    approvedValue: order ? order.approvedValue : null as number | null, enforceValue: order?.enforceValue ?? true,
  }))
  const [lines, setLines] = useState<SalesLine[]>(() => order?.lines ?? quote?.lines.map((l) => copyLine(l)) ?? [blankLine()])

  const status = order?.status ?? 1
  const manage = can('sales.orders.manage')
  const editable = manage && status <= 2
  const direct = own.orderType === 3
  const company = useCompany(header, !order)
  const { save, err, busy } = useSalesDocument<CustomerOrder>({
    path: '/customer-orders', home: '/sales/orders', record: order, editable, invalidate: ['/quotes'],
    body: () => ({ ...header, ...own, companyId: company.companyId, branchId: company.branchId, approvedValue: direct ? 0 : own.approvedValue ?? 0, quoteId: order ? null : quote?.id, lines: linesBody(lines) }),
  })
  const fromQuote = !!quote || !!order?.quote
  const goodsLeft = order?.lines.some((l) => l.materialId && (l.deliveredQuantity ?? 0) < (l.quantity ?? 0))
  const canInvoice = status === 2 && can('sales.invoices.manage')
  const canDeliver = status === 2 && goodsLeft && can('sales.orders.manage', 'sales.invoices.manage')

  return (
    <form onSubmit={(e) => { e.preventDefault(); save.mutate({}) }} className="space-y-6">
      <PageHeader sticky back={{ to: '/sales/orders', label: 'Sales orders' }} title={order?.orderNo ?? (order ? 'Draft order' : 'New sales order')} status={order && <DocumentStatus status={status} labels={orderStatuses} />} actions={<>
        {editable && <Button type="submit" variant="secondary" disabled={busy}>{status === 1 ? 'Save draft' : 'Save changes'}</Button>}
        {editable && status === 1 && <Button type="button" disabled={busy} onClick={() => save.mutate({ action: 'activate' })}>Save and activate</Button>}
        {order && <Button type="button" variant="secondary" icon="print" onClick={() => navigate(`/sales/orders/${order.id}/print`)}>Print / PDF</Button>}
        {canDeliver && <Button type="button" variant={canInvoice ? 'secondary' : 'primary'} onClick={() => navigate(`/sales/challans/new?orderId=${order!.id}`)}>Create delivery challan</Button>}
        {canInvoice && <Button type="button" onClick={() => navigate(`/sales/invoices/new?orderId=${order!.id}`)}>Create invoice</Button>}
        {order && manage && <ActionMenu items={[
          status === 2 && { label: 'Close order', disabled: busy, onSelect: () => save.mutate({ action: 'close' }) },
          status <= 2 && { label: 'Cancel order…', danger: true, onSelect: () => { setReason(''); setCancelling(true) } },
        ]} />}
      </>} />

      <SaveProblem problem={save.problem} shown={[...partyFields, 'orderType', 'customerReference', 'orderDate', 'expectedDelivery', 'validFrom', 'validTo', ...(direct ? [] : ['approvedValue'])]} />
      {quote && !order && <Notice>From quote {quote.quoteNo}. Saving this order marks the quote as ordered.</Notice>}

      <div className="grid gap-6 xl:grid-cols-[minmax(0,1fr)_22rem] xl:items-start">
        <PartyCard header={header} onChange={setHeader} company={company} err={err} editable={editable} customerLocked={status === 2 || fromQuote}>
          <Field label="Type" error={err('orderType')}>
            <Select value={own.orderType} disabled={status === 2} onChange={(e) => {
              const orderType = Number(e.target.value) as 1 | 2 | 3
              setOwn({ ...own, orderType })
              if (orderType === 3) setLines(lines.filter((l) => l.itemKind !== null))
            }}>
              {[3, 1, 2].map((t) => <option key={t} value={t}>{orderTypes[t]}</option>)}
            </Select>
          </Field>
          <Field label={direct ? 'Customer reference' : "Customer's PO / WO number"} error={err('customerReference')}>
            <Input required={!direct} value={own.customerReference} onChange={(e) => setOwn({ ...own, customerReference: e.target.value })} />
          </Field>
          <Field label="Order date" error={err('orderDate')}><Input type="date" required value={own.orderDate} onChange={(e) => setOwn({ ...own, orderDate: e.target.value })} /></Field>
          <Field label="Expected delivery" error={err('expectedDelivery')}><Input type="date" value={own.expectedDelivery ?? ''} onChange={(e) => setOwn({ ...own, expectedDelivery: e.target.value || null })} /></Field>
          {!direct && <>
            <Field label="Valid from" error={err('validFrom')}><Input type="date" value={own.validFrom ?? ''} onChange={(e) => setOwn({ ...own, validFrom: e.target.value || null })} /></Field>
            <Field label="Valid to" error={err('validTo')}><Input type="date" value={own.validTo ?? ''} onChange={(e) => setOwn({ ...own, validTo: e.target.value || null })} /></Field>
            <Field label="Approved value (before tax)" error={err('approvedValue')} hint="Blank uses the total of the lines">
              <Input type="number" step="any" min="0" value={own.approvedValue ?? ''} onChange={(e) => setOwn({ ...own, approvedValue: numberOf(e.target.value) })} />
            </Field>
          </>}
          <label className="flex min-h-9 items-center gap-2 self-end text-sm">
            <input type="checkbox" checked={own.enforceValue} onChange={(e) => setOwn({ ...own, enforceValue: e.target.checked })} /> Block billing beyond this order's value
          </label>
        </PartyCard>
        <TotalsCard document={order} label="Order total">
          {order && status !== 1 && order.approvedValue > 0 && (
            <div className="mb-4 space-y-3 border-b border-rule pb-4 text-sm">
              <SettlementStrip label="Billing" segments={[{ label: 'Billed', value: order.billedAmount, fill: 'bg-fill-good' }, { label: 'Left to bill', value: order.remainingValue, fill: 'bg-fill-calm' }]} />
              <dl className="space-y-1.5">
                <MoneyRow label="Billed (before tax)" value={order.billedAmount} />
                <MoneyRow label={`Left of ₹${order.approvedValue.toLocaleString('en-IN')}`} value={order.remainingValue} />
              </dl>
            </div>
          )}
        </TotalsCard>
      </div>
      <LinesCard lines={lines} onChange={setLines} blank={() => blankLine(direct ? 1 : null)} editable={editable} errors={save.problem?.errors} rule={direct ? 'items' : 'scope'} />
      <NotesCard header={header} onChange={setHeader} err={err} editable={editable} document="order" />
      {order && <LinkedCard groups={[
        order.quote && { label: 'Quote', to: '/sales/quotes', items: [order.quote], statuses: quoteStatuses },
        { label: 'Delivery challan', to: '/sales/challans', items: order.challans, statuses: challanStatuses },
        { label: 'Invoice', to: '/sales/invoices', items: order.invoices, statuses: invoiceStatuses },
      ]} />}
      {order && <Attachments entityType="CustomerOrder" entityId={order.id} canEdit={editable} />}

      <Modal title="Cancel order" open={cancelling} onClose={() => setCancelling(false)}>
        <div className="space-y-4">
          {order?.quote && <p className="text-sm text-ink-2">The quote it came from can then be used again.</p>}
          <Field label="Reason" error={err('remarks')}><Input value={reason} onChange={(e) => setReason(e.target.value)} /></Field>
          {save.problem && !save.problem.errors && <Alert>{save.problem.title}</Alert>}
          <DialogFooter><Button type="button" variant="danger" disabled={!reason.trim() || busy} onClick={() => save.mutate({ action: 'cancel', remarks: reason })}>Cancel order</Button></DialogFooter>
        </div>
      </Modal>
    </form>
  )
}
