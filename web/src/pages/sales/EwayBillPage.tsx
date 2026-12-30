import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { ApiError, api, json } from '../../lib/api'
import { useAccess } from '../../lib/access'
import { useSave } from '../../lib/useSave'
import { date, money, today } from '../../lib/format'
import { DocumentStatus } from '../../components/DocumentStatus'
import { Attachments } from '../../components/Attachments'
import { ActionMenu, Alert, Button, Card, DialogFooter, Field, Input, Modal, Notice, PageHeader, PageState, Select, TotalRow, fieldErrors } from '../../components/ui'
import { download } from '../reports/download'
import { AddressFields, SaveProblem } from './SalesForm'
import { useSalesDocument } from './salesDocument'
import { ewayStatuses, transportModes, type EwayBill } from './salesTypes'

const portal = 'https://ewaybillgst.gov.in'

export function EwayBillPage() {
  const { id } = useParams()
  const bill = useQuery({ queryKey: ['/eway-bills', id], queryFn: () => api<EwayBill>(`/eway-bills/${id}`) })
  if (!bill.data) return <PageState error={bill.isError && 'This e-way bill could not be loaded.'} />
  return <Editor key={bill.data.rowVersion} bill={bill.data} />
}

function Editor({ bill }: { bill: EwayBill }) {
  const { can } = useAccess()
  const purposes = useQuery({ queryKey: ['/eway-bills', 'purposes'], queryFn: () => api<{ id: number; name: string }[]>('/eway-bills/purposes'), staleTime: Infinity }).data ?? []
  const [form, setForm] = useState(() => ({
    subSupplyType: bill.subSupplyType, subSupplyDescription: bill.subSupplyDescription, dispatchAddress: bill.dispatchAddress, deliveryAddress: bill.deliveryAddress,
    transportMode: bill.transportMode, distanceKm: bill.distanceKm, transporterId: bill.transporterId, transporterName: bill.transporterName, vehicleNo: bill.vehicleNo,
    overDimensional: bill.overDimensional, transportDocNo: bill.transportDocNo, transportDocDate: bill.transportDocDate,
  }))
  const [dialog, setDialog] = useState<'number' | 'cancel' | null>(null)
  const [reason, setReason] = useState('')
  const [fileError, setFileError] = useState('')
  const status = bill.status
  const manage = can('sales.orders.manage', 'sales.invoices.manage')
  const editable = manage && status === 1
  const live = status === 2 || status === 4
  const { save, remove, err, busy } = useSalesDocument<EwayBill>({ path: '/eway-bills', home: '/sales/eway-bills', record: bill, editable, body: () => form, invalidate: ['/invoices', '/delivery-challans'] })
  const changed = Object.entries(form).some(([k, v]) => JSON.stringify(v) !== JSON.stringify(bill[k as keyof EwayBill]))
  const ready = editable && !changed && bill.missing.length === 0

  async function file() {
    setFileError('')
    try {
      await download(`/eway-bills/${bill.id}/file`, `eway-${bill.documentNo.replace(/[^0-9A-Za-z-]+/g, '-')}.json`)
    } catch (e) {
      setFileError((e instanceof ApiError && e.problem.title) || 'The file could not be made. Try again.')
    }
  }

  return (
    <form onSubmit={(e) => { e.preventDefault(); save.mutate({}) }} className="space-y-6">
      <PageHeader sticky back={{ to: '/sales/eway-bills', label: 'E-way bills' }} title={bill.ewayBillNo ? bill.ewayBillNo.replace(/(\d{4})(?=\d)/g, '$1 ') : `E-way bill for ${bill.documentNo}`} status={<DocumentStatus status={status} labels={ewayStatuses} />} actions={<>
        {editable && <Button type="submit" variant={ready ? 'secondary' : 'primary'} disabled={busy}>Save details</Button>}
        {editable && <Button type="button" variant="secondary" disabled={changed} title={changed ? 'Save the details first' : undefined} onClick={() => setDialog('number')}>Record the number</Button>}
        {editable && <Button type="button" variant={ready ? 'primary' : 'secondary'} icon="download" disabled={!ready} onClick={() => void file()}>Download portal file</Button>}
        {manage && <ActionMenu items={[
          live && { label: 'Correct number or validity', onSelect: () => setDialog('number') },
          live && { label: 'Cancel e-way bill…', danger: true, onSelect: () => { setReason(''); setDialog('cancel') } },
          status === 1 && { label: 'Delete draft', danger: true, disabled: busy, onSelect: () => remove.mutate(undefined) },
        ]} />}
      </>} />

      <SaveProblem problem={save.problem ?? remove.problem} shown={['subSupplyType', 'subSupplyDescription', 'distanceKm', 'transportMode', 'transporterId', 'transporterName', 'vehicleNo', 'transportDocNo', 'transportDocDate', 'remarks']} />
      {fileError && <Alert>{fileError}</Alert>}
      {status === 3 && <Notice tone="bad">Cancelled: {bill.cancelReason}</Notice>}
      {status === 4 && <Notice tone="warn">It was valid until {date(bill.validUntil)}. If the goods are still on the way, extend it on the <a className="link" href={portal} target="_blank" rel="noreferrer">e-way bill portal</a>, then correct the validity here.</Notice>}
      {status === 1 && (changed ? <Notice>Save the details to check them again.</Notice> : bill.missing.length > 0 ? (
        <Notice tone="warn">
          <p className="font-medium">The portal still needs:</p>
          <ul className="mt-1 list-disc space-y-0.5 pl-5">{bill.missing.map((m) => <li key={m}>{m}</li>)}</ul>
        </Notice>
      ) : (
        <Notice tone="good">
          <p className="font-medium">The details are complete.</p>
          <ol className="mt-1 list-decimal space-y-0.5 pl-5">
            <li>Download the portal file.</li>
            <li>On the <a className="link" href={portal} target="_blank" rel="noreferrer">e-way bill portal</a>, open E-Waybill, then Generate Bulk, and upload it. You can also type the details in yourself.</li>
            <li>Come back and record the 12-digit number it gives you.</li>
          </ol>
        </Notice>
      ))}

      <div className="grid gap-6 xl:grid-cols-[minmax(0,1fr)_22rem] xl:items-start">
        <Card title="Transport">
          <fieldset disabled={!editable} className="grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
            <Field label="Purpose" error={err('subSupplyType')}>
              <Select value={form.subSupplyType} onChange={(e) => setForm({ ...form, subSupplyType: Number(e.target.value) })}>{purposes.map((p) => <option key={p.id} value={p.id}>{p.name}</option>)}</Select>
            </Field>
            {form.subSupplyType === 8 && <Field label="Purpose in words" error={err('subSupplyDescription')}><Input maxLength={20} value={form.subSupplyDescription ?? ''} onChange={(e) => setForm({ ...form, subSupplyDescription: e.target.value || null })} /></Field>}
            <Field label="Distance (km)" error={err('distanceKm')} hint="By road from dispatch to delivery">
              <Input type="number" min="0" max="4000" value={form.distanceKm || ''} onChange={(e) => setForm({ ...form, distanceKm: Number(e.target.value) })} />
            </Field>
            <Field label="Mode" error={err('transportMode')}>
              <Select value={form.transportMode ?? ''} onChange={(e) => setForm({ ...form, transportMode: Number(e.target.value) || null })}><option value="">Transporter will add it</option>{Object.entries(transportModes).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select>
            </Field>
            <Field label="Vehicle number" error={err('vehicleNo')}><Input value={form.vehicleNo ?? ''} onChange={(e) => setForm({ ...form, vehicleNo: e.target.value || null })} /></Field>
            <Field label="Transporter" error={err('transporterName')}><Input value={form.transporterName ?? ''} onChange={(e) => setForm({ ...form, transporterName: e.target.value || null })} /></Field>
            <Field label="Transporter id (GSTIN or TRANSIN)" error={err('transporterId')}><Input maxLength={15} value={form.transporterId ?? ''} onChange={(e) => setForm({ ...form, transporterId: e.target.value || null })} /></Field>
            <Field label="LR / transport document number" error={err('transportDocNo')}><Input maxLength={15} value={form.transportDocNo ?? ''} onChange={(e) => setForm({ ...form, transportDocNo: e.target.value || null })} /></Field>
            <Field label="Transport document date" error={err('transportDocDate')}><Input type="date" value={form.transportDocDate ?? ''} onChange={(e) => setForm({ ...form, transportDocDate: e.target.value || null })} /></Field>
            <label className="flex min-h-9 items-center gap-2 self-end text-sm"><input type="checkbox" checked={form.overDimensional} onChange={(e) => setForm({ ...form, overDimensional: e.target.checked })} /> Over-dimensional cargo</label>
          </fieldset>
        </Card>
        <Card title="Document">
          <dl className="space-y-1.5 text-sm">
            <TotalRow label={bill.invoiceId ? 'Invoice' : 'Challan'} value={<Link className="link" to={bill.invoiceId ? `/sales/invoices/${bill.invoiceId}` : `/sales/challans/${bill.challanId}`}>{bill.documentNo}</Link>} />
            <TotalRow label="Date" value={date(bill.documentDate)} />
            <div className="flex justify-between gap-4 text-ink-2"><dt>Customer</dt><dd className="text-right">{bill.customerName}</dd></div>
            <TotalRow label="Customer GSTIN" value={bill.customerTaxNo ?? 'Not registered'} />
            <TotalRow label="Value" value={`₹${money(bill.documentValue)}`} strong />
            {bill.generatedOn && <TotalRow label="Generated on" value={date(bill.generatedOn)} />}
            {bill.validUntil && <TotalRow label="Valid until" value={date(bill.validUntil)} />}
          </dl>
        </Card>
      </div>
      <div className="grid gap-6 lg:grid-cols-2 lg:items-start">
        <Card title="Dispatch from"><fieldset disabled={!editable} className="min-w-0"><AddressFields value={form.dispatchAddress} onChange={(dispatchAddress) => setForm({ ...form, dispatchAddress })} err={(k) => err(`dispatchAddress.${k}`)} /></fieldset></Card>
        <Card title="Deliver to"><fieldset disabled={!editable} className="min-w-0"><AddressFields value={form.deliveryAddress} onChange={(deliveryAddress) => setForm({ ...form, deliveryAddress })} err={(k) => err(`deliveryAddress.${k}`)} /></fieldset></Card>
      </div>
      <Attachments entityType="EwayBill" entityId={bill.id} canEdit={manage && status !== 3} />

      {dialog === 'number' && <NumberDialog bill={bill} onClose={() => setDialog(null)} />}
      <Modal title="Cancel e-way bill" open={dialog === 'cancel'} onClose={() => setDialog(null)}>
        <div className="space-y-4">
          <p className="text-sm text-ink-2">Cancel it on the <a className="link" href={portal} target="_blank" rel="noreferrer">e-way bill portal</a> first. The portal allows this within 24 hours, unless the goods were already checked on the way. This only records it here, so that you can prepare a new one.</p>
          <Field label="Reason" error={err('remarks')}><Input value={reason} onChange={(e) => setReason(e.target.value)} /></Field>
          {save.problem && !save.problem.errors && <Alert>{save.problem.title}</Alert>}
          <DialogFooter><Button type="button" variant="danger" disabled={!reason.trim() || busy} onClick={() => save.mutate({ action: 'cancel', remarks: reason })}>Cancel e-way bill</Button></DialogFooter>
        </div>
      </Modal>
    </form>
  )
}

function NumberDialog({ bill, onClose }: { bill: EwayBill; onClose: () => void }) {
  const [form, setForm] = useState({ ewayBillNo: bill.ewayBillNo ?? '', generatedOn: bill.generatedOn ?? today(), validUntil: bill.validUntil })
  const save = useSave(() => api<EwayBill>(`/eway-bills/${bill.id}/number`, json({ ...form, rowVersion: bill.rowVersion })), [['/eway-bills'], ['/invoices'], ['/delivery-challans']], onClose)
  const err = (name: string) => fieldErrors(save.problem?.errors, name)
  return (
    <Modal title="Record the e-way bill number" open onClose={onClose}>
      <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); save.mutate(undefined) }}>
        <Field label="E-way bill number" error={err('ewayBillNo')} hint="12 digits, from the portal"><Input required inputMode="numeric" autoComplete="off" value={form.ewayBillNo} onChange={(e) => setForm({ ...form, ewayBillNo: e.target.value })} /></Field>
        <div className="grid gap-4 sm:grid-cols-2">
          <Field label="Generated on" error={err('generatedOn')}><Input required type="date" value={form.generatedOn} onChange={(e) => setForm({ ...form, generatedOn: e.target.value })} /></Field>
          <Field label="Valid until" error={err('validUntil')} hint={bill.distanceKm ? 'Blank works it out from the distance' : 'As shown on the portal'}><Input type="date" required={!bill.distanceKm} value={form.validUntil ?? ''} onChange={(e) => setForm({ ...form, validUntil: e.target.value || null })} /></Field>
        </div>
        {save.problem && !save.problem.errors && <Alert>{save.problem.title}</Alert>}
        <DialogFooter><Button type="submit" disabled={save.isPending}>Save number</Button></DialogFooter>
      </form>
    </Modal>
  )
}
