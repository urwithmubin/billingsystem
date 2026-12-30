import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { useNavigate, useParams, useSearchParams } from 'react-router-dom'
import { api } from '../../lib/api'
import type { Paged } from '../../lib/types'
import { useAccess } from '../../lib/access'
import { date, today } from '../../lib/format'
import { DocumentStatus } from '../../components/DocumentStatus'
import { Attachments } from '../../components/Attachments'
import { ActionMenu, Alert, Button, Card, DialogFooter, Field, Input, Modal, Notice, PageHeader, PageState, Select } from '../../components/ui'
import { LinesCard, LinkedCard, NotesCard, PartyCard, SaveProblem, TotalsCard } from './SalesForm'
import { blankLine, copyLine, headerOf, linesBody, partyFields, useCompany, useSalesDocument } from './salesDocument'
import { useNewEwayBill } from './useEwayBill'
import { challanStatuses, challanTypes, ewayStatuses, transportModes, type Challan, type CustomerOrder, type OrderRow, type SalesLine } from './salesTypes'

export function ChallanPage() {
  const { id } = useParams()
  const [params] = useSearchParams()
  const orderId = id ? null : params.get('orderId')
  const challan = useQuery({ queryKey: ['/delivery-challans', id], queryFn: () => api<Challan>(`/delivery-challans/${id}`), enabled: !!id })
  const order = useQuery({ queryKey: ['/customer-orders', orderId], queryFn: () => api<CustomerOrder>(`/customer-orders/${orderId}`), enabled: !!orderId })
  if (id && !challan.data) return <PageState error={challan.isError && 'This challan could not be loaded.'} />
  if (orderId && !order.data) return <PageState error={order.isError && 'The order could not be loaded.'} />
  return <Editor key={challan.data?.rowVersion ?? `new-${orderId}`} challan={challan.data ?? null} order={order.data ?? null} />
}

/** What is still to be delivered on an order. */
const toDeliver = (o: CustomerOrder) => o.lines.filter((l) => l.materialId && (l.quantity ?? 0) > (l.deliveredQuantity ?? 0)).map((l) => copyLine(l, Number(((l.quantity ?? 0) - (l.deliveredQuantity ?? 0)).toFixed(6))))

const goodsLine = () => blankLine(1)

function Editor({ challan, order }: { challan: Challan | null; order: CustomerOrder | null }) {
  const { can } = useAccess()
  const navigate = useNavigate()
  const [dialog, setDialog] = useState<'deliver' | 'return' | 'cancel' | null>(null)
  const [reason, setReason] = useState('')
  const [deliveredOn, setDeliveredOn] = useState(today())
  const [header, setHeader] = useState(() => ({ ...headerOf(challan ?? order), ...(challan ? {} : { remarks: null, terms: null }) }))
  const [own, setOwn] = useState(() => ({
    challanDate: challan?.challanDate ?? today(), challanType: challan?.challanType ?? 1, referenceNo: challan?.referenceNo ?? (order?.customerReference || null), customerOrderId: challan?.customerOrderId ?? order?.id ?? null,
    transportMode: challan ? challan.transportMode : 1 as number | null, transporterName: challan?.transporterName ?? null, vehicleNo: challan?.vehicleNo ?? null, transportDocNo: challan?.transportDocNo ?? null,
  }))
  const [lines, setLines] = useState<SalesLine[]>(() => {
    const start = challan?.lines ?? (order ? toDeliver(order) : [])
    return start.length ? start : [goodsLine()]
  })
  const [picking, setPicking] = useState('')

  const status = challan?.status ?? 1
  const manage = can('sales.orders.manage', 'sales.invoices.manage')
  const editable = manage && status === 1
  const out = status === 2 || status === 3
  const company = useCompany(header, !challan)
  const { save, remove, err, busy } = useSalesDocument<Challan>({
    path: '/delivery-challans', home: '/sales/challans', record: challan, editable, invalidate: ['/customer-orders'],
    body: () => ({ ...header, ...own, companyId: company.companyId, branchId: company.branchId, lines: linesBody(lines) }),
    onSaved: () => setDialog(null),
  })
  const eway = useNewEwayBill()
  const orders = useQuery({
    queryKey: ['/customer-orders', 'active', header.customerId], enabled: editable && !!header.customerId,
    queryFn: () => api<Paged<OrderRow>>(`/customer-orders?customerId=${header.customerId}&status=2&pageSize=100`),
  }).data?.items ?? []

  /** Picking an order fills in what is left to deliver on it. */
  async function pickOrder(id: string) {
    setPicking('')
    if (!id) return setOwn({ ...own, customerOrderId: null })
    try {
      const o = await api<CustomerOrder>(`/customer-orders/${id}`)
      setHeader({ ...headerOf(o), remarks: header.remarks, terms: header.terms })
      setOwn({ ...own, customerOrderId: o.id, referenceNo: own.referenceNo ?? (o.customerReference || null) })
      const left = toDeliver(o)
      if (left.length) setLines(left)
      else if (o.lines.some((l) => l.materialId)) setPicking('Everything on this order is already on a challan.')
    } catch {
      setPicking('The order could not be loaded. Try again.')
    }
  }

  return (
    <form onSubmit={(e) => { e.preventDefault(); save.mutate({}) }} className="space-y-6">
      <PageHeader sticky back={{ to: '/sales/challans', label: 'Delivery challans' }} title={challan?.challanNo ?? (challan ? 'Draft challan' : 'New delivery challan')} status={challan && <DocumentStatus status={status} labels={challanStatuses} />} actions={<>
        {editable && <Button type="submit" variant="secondary" disabled={busy}>Save draft</Button>}
        {editable && <Button type="button" disabled={busy} onClick={() => save.mutate({ action: 'issue' })}>Issue challan</Button>}
        {challan && status !== 1 && <Button type="button" variant="secondary" icon="print" onClick={() => navigate(`/sales/challans/${challan.id}/print`)}>Print / PDF</Button>}
        {out && !challan?.ewayBill && manage && <Button type="button" variant="secondary" disabled={eway.isPending} onClick={() => eway.mutate({ challanId: challan!.id })}>Create e-way bill</Button>}
        {out && can('sales.invoices.manage') && <Button type="button" variant={status === 2 ? 'secondary' : 'primary'} onClick={() => navigate(`/sales/invoices/new?challanIds=${challan!.id}`)}>Create invoice</Button>}
        {status === 2 && manage && <Button type="button" onClick={() => setDialog('deliver')}>Mark as delivered</Button>}
        {challan && manage && <ActionMenu items={[
          status === 1 && { label: 'Print preview', onSelect: () => navigate(`/sales/challans/${challan.id}/print`) },
          out && { label: 'Goods came back…', onSelect: () => { setReason(''); setDialog('return') } },
          out && { label: 'Cancel challan…', danger: true, onSelect: () => { setReason(''); setDialog('cancel') } },
          status === 1 && { label: 'Delete draft', danger: true, disabled: busy, onSelect: () => remove.mutate(undefined) },
        ]} />}
      </>} />

      <SaveProblem problem={save.problem ?? remove.problem} shown={[...partyFields, 'challanDate', 'challanType', 'referenceNo', 'customerOrderId', 'transportMode', 'transporterName', 'vehicleNo', 'transportDocNo', 'date']} />
      <SaveProblem problem={eway.problem} />
      {(status === 4 || status === 5) && <Notice tone={status === 5 ? 'bad' : 'warn'}>{status === 5 ? 'Cancelled' : 'Goods came back'}: {challan?.closeReason}</Notice>}
      {challan?.deliveredOn && <p className="text-sm text-muted">Delivered on {date(challan.deliveredOn)}.</p>}

      <div className="grid gap-6 xl:grid-cols-[minmax(0,1fr)_22rem] xl:items-start">
        <PartyCard header={header} onChange={setHeader} company={company} err={err} editable={editable} onCustomer={() => setOwn({ ...own, customerOrderId: null })}>
          <Field label="Sales order" error={err('customerOrderId') ?? (picking ? [picking] : undefined)} hint="Fills in what is left to deliver">
            <Select value={own.customerOrderId ?? ''} onChange={(e) => void pickOrder(e.target.value)}>
              <option value="">–</option>
              {own.customerOrderId && !orders.some((o) => o.id === own.customerOrderId) && <option value={own.customerOrderId}>{challan?.customerOrderNo ?? order?.orderNo}</option>}
              {orders.map((o) => <option key={o.id} value={o.id}>{[o.orderNo, o.customerReference].filter(Boolean).join(' · ')}</option>)}
            </Select>
          </Field>
          <Field label="Purpose" error={err('challanType')}>
            <Select value={own.challanType} onChange={(e) => setOwn({ ...own, challanType: Number(e.target.value) })}>{Object.entries(challanTypes).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select>
          </Field>
          <Field label="Challan date" error={err('challanDate')}><Input type="date" required value={own.challanDate} onChange={(e) => setOwn({ ...own, challanDate: e.target.value })} /></Field>
          <Field label="Reference number" error={err('referenceNo')}><Input value={own.referenceNo ?? ''} onChange={(e) => setOwn({ ...own, referenceNo: e.target.value || null })} /></Field>
        </PartyCard>
        <TotalsCard document={challan} label="Value of goods" />
      </div>
      <LinesCard lines={lines} onChange={setLines} blank={goodsLine} editable={editable} errors={save.problem?.errors} rule="goods" />
      <Card title="Transport">
        <fieldset disabled={!editable} className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
          <Field label="Mode" error={err('transportMode')}>
            <Select value={own.transportMode ?? ''} onChange={(e) => setOwn({ ...own, transportMode: Number(e.target.value) || null })}><option value="">–</option>{Object.entries(transportModes).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select>
          </Field>
          <Field label="Transporter" error={err('transporterName')}><Input value={own.transporterName ?? ''} onChange={(e) => setOwn({ ...own, transporterName: e.target.value || null })} /></Field>
          <Field label="Vehicle number" error={err('vehicleNo')}><Input value={own.vehicleNo ?? ''} onChange={(e) => setOwn({ ...own, vehicleNo: e.target.value || null })} /></Field>
          <Field label="LR / transport document number" error={err('transportDocNo')}><Input value={own.transportDocNo ?? ''} onChange={(e) => setOwn({ ...own, transportDocNo: e.target.value || null })} /></Field>
        </fieldset>
      </Card>
      <NotesCard header={header} onChange={setHeader} err={err} editable={editable} document="challan" />
      {challan && <LinkedCard groups={[
        !!challan.customerOrderId && { label: 'Sales order', to: '/sales/orders', items: [{ id: challan.customerOrderId, number: challan.customerOrderNo }] },
        !!challan.invoiceId && { label: 'Invoice', to: '/sales/invoices', items: [{ id: challan.invoiceId, number: challan.invoiceNo }] },
        !!challan.ewayBill && { label: 'E-way bill', to: '/sales/eway-bills', items: [challan.ewayBill], statuses: ewayStatuses },
      ]} />}
      {challan && <Attachments entityType="DeliveryChallan" entityId={challan.id} canEdit={manage && status !== 5} />}

      <Modal title={dialog === 'deliver' ? 'Mark as delivered' : dialog === 'return' ? 'Goods came back' : 'Cancel challan'} open={dialog !== null} onClose={() => setDialog(null)}>
        <div className="space-y-4">
          {dialog === 'deliver'
            ? <Field label="Delivered on" error={err('date')}><Input type="date" className="w-44" value={deliveredOn} onChange={(e) => setDeliveredOn(e.target.value)} /></Field>
            : <>
              <p className="text-sm text-ink-2">{dialog === 'return' ? 'The challan stays on record as returned, and its quantities count as not delivered.' : 'The number stays used and the challan stays on record as cancelled.'}</p>
              <Field label="Reason" error={err('remarks')}><Input value={reason} onChange={(e) => setReason(e.target.value)} /></Field>
            </>}
          {save.problem && !save.problem.errors && <Alert>{save.problem.title}</Alert>}
          <DialogFooter>
            {dialog === 'deliver'
              ? <Button type="button" disabled={!deliveredOn || busy} onClick={() => save.mutate({ action: 'deliver', date: deliveredOn })}>Mark as delivered</Button>
              : <Button type="button" variant={dialog === 'cancel' ? 'danger' : 'primary'} disabled={!reason.trim() || busy} onClick={() => save.mutate({ action: dialog!, remarks: reason })}>{dialog === 'cancel' ? 'Cancel challan' : 'Record the return'}</Button>}
          </DialogFooter>
        </div>
      </Modal>
    </form>
  )
}
