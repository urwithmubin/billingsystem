import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useDeferredValue, useState, type FormEvent } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { api, json } from '../../lib/api'
import type { Paged } from '../../lib/types'
import { useAccess } from '../../lib/access'
import { useSave } from '../../lib/useSave'
import { useList } from '../../lib/options'
import { date, money, today } from '../../lib/format'
import { DataTable, Pager } from '../../components/DataTable'
import { DocumentStatus } from '../../components/DocumentStatus'
import { Attachments } from '../../components/Attachments'
import { Alert, Button, Card, Field, Input, Modal, Select, fieldErrors } from '../../components/ui'
import { orderStatuses, type CustomerOrder } from './salesTypes'

export function OrdersPage() {
  const { can } = useAccess()
  const [page, setPage] = useState(1)
  const [search, setSearch] = useState('')
  const [editing, setEditing] = useState<CustomerOrder | 'new' | null>(null)
  const term = useDeferredValue(search)
  const rows = useQuery({
    queryKey: ['/customer-orders', term, page],
    queryFn: () => api<Paged<CustomerOrder>>(`/customer-orders?search=${encodeURIComponent(term)}&page=${page}&pageSize=25`),
  })

  return (
    <div className="space-y-6">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <h1 className="text-2xl font-semibold text-slate-900">Customer POs and work orders</h1>
        {can('sales.orders.manage') && <Button onClick={() => setEditing('new')}>New PO / work order</Button>}
      </div>
      <Card title={rows.data ? `${rows.data.total} orders` : ''} actions={<Input placeholder="Number, reference or customer" className="w-56" value={search} onChange={(e) => { setSearch(e.target.value); setPage(1) }} />}>
        <DataTable
          rows={rows.data?.items}
          loading={rows.isLoading}
          onRowClick={setEditing}
          empty="No customer POs or work orders yet."
          columns={[
            { header: 'Number', cell: (o) => <span className="font-medium text-brand-700">{o.orderNo ?? 'Draft'}</span> },
            { header: 'Customer ref.', cell: (o) => o.customerReference },
            { header: 'Customer', cell: (o) => o.customerName, className: 'hidden md:table-cell' },
            { header: 'Valid to', cell: (o) => date(o.validTo), className: 'hidden lg:table-cell whitespace-nowrap' },
            { header: 'Value', cell: (o) => money(o.approvedValue), className: 'text-right' },
            { header: 'Billed', cell: (o) => money(o.billedAmount), className: 'text-right hidden md:table-cell' },
            { header: 'Remaining', cell: (o) => money(o.remainingValue), className: 'text-right' },
            { header: 'Status', cell: (o) => <DocumentStatus status={o.status} labels={orderStatuses} /> },
          ]}
        />
        {rows.data && <Pager page={page} pageSize={rows.data.pageSize} total={rows.data.total} onPage={setPage} />}
      </Card>
      {editing && <OrderEditor order={editing === 'new' ? null : editing} onClose={() => setEditing(null)} />}
    </div>
  )
}

function OrderEditor({ order, onClose }: { order: CustomerOrder | null; onClose: () => void }) {
  const { can } = useAccess()
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const companies = useList('/companies')
  const customers = useList('/customers')
  const projects = useList('/projects')
  const [form, setForm] = useState(() => ({
    orderType: order?.orderType ?? 1, customerReference: order?.customerReference ?? '', orderDate: order?.orderDate ?? today(),
    companyId: order?.companyId ?? (companies.length === 1 ? companies[0].id : ''), customerId: order?.customerId ?? '', projectId: order?.projectId ?? null,
    validFrom: order?.validFrom ?? null, validTo: order?.validTo ?? null, approvedValue: order?.approvedValue ?? null as number | null,
    enforceValue: order?.enforceValue ?? true, remarks: order?.remarks ?? null,
  }))
  const [lines, setLines] = useState(() => order?.lines ?? [])
  const [reason, setReason] = useState('')
  const editable = can('sales.orders.manage') && (!order || order.status <= 2)
  const save = useSave(async (action: string | null) => {
    let saved = order
    if (editable && action !== 'close' && action !== 'cancel') {
      saved = await api<CustomerOrder>(order ? `/customer-orders/${order.id}` : '/customer-orders',
        json({ ...form, approvedValue: form.approvedValue ?? 0, lines, rowVersion: order?.rowVersion }, order ? 'PUT' : 'POST'))
    }
    if (action) saved = await api<CustomerOrder>(`/customer-orders/${saved!.id}/${action}`, json({ remarks: reason || null, rowVersion: saved!.rowVersion }))
    return saved
  }, [['/customer-orders']], (saved) => {
    queryClient.setQueryData(['/customer-orders', saved?.id], saved)
    onClose()
  })
  const err = (name: string) => fieldErrors(save.problem?.errors, name)

  function submit(e: FormEvent) {
    e.preventDefault()
    save.mutate(null)
  }

  return (
    <Modal title={order ? `${order.orderNo ?? 'Draft order'} · ${order.customerReference}` : 'New PO / work order'} open onClose={onClose}>
      <form onSubmit={submit} className="space-y-4">
        {save.problem && !save.problem.errors && <Alert>{save.problem.title}</Alert>}
        {order && order.status === 2 && (
          <p className="rounded-md bg-slate-50 px-3 py-2 text-sm text-slate-700">
            Billed ₹{money(order.billedAmount)} of ₹{money(order.approvedValue)} · ₹{money(order.remainingValue)} left ·{' '}
            <button type="button" className="text-brand-700 hover:underline" onClick={() => navigate(`/sales/invoices?customerId=${order.customerId}`)}>see invoices</button>
          </p>
        )}
        <fieldset disabled={!editable} className="grid gap-4 sm:grid-cols-2">
          <Field label="Type" error={err('orderType')}>
            <Select value={form.orderType} disabled={order?.status === 2} onChange={(e) => setForm({ ...form, orderType: Number(e.target.value) as 1 | 2 })}>
              <option value={1}>Purchase order</option>
              <option value={2}>Work order</option>
            </Select>
          </Field>
          <Field label="Customer's PO / WO number" error={err('customerReference')}>
            <Input required value={form.customerReference} onChange={(e) => setForm({ ...form, customerReference: e.target.value })} />
          </Field>
          <Field label="Company" error={err('companyId')}>
            <Select required disabled={order?.status === 2} value={form.companyId} onChange={(e) => setForm({ ...form, companyId: e.target.value })}>
              <option value="">Select…</option>
              {companies.map((c) => <option key={c.id} value={c.id}>{c.code} · {c.legalName}</option>)}
            </Select>
          </Field>
          <Field label="Customer" error={err('customerId')}>
            <Select required disabled={order?.status === 2} value={form.customerId} onChange={(e) => setForm({ ...form, customerId: e.target.value })}>
              <option value="">Select…</option>
              {customers.map((c) => <option key={c.id} value={c.id}>{c.code} · {c.legalName}</option>)}
            </Select>
          </Field>
          <Field label="Project" error={err('projectId')}>
            <Select value={form.projectId ?? ''} onChange={(e) => setForm({ ...form, projectId: e.target.value || null })}>
              <option value="">–</option>
              {projects.filter((p) => p.companyId === form.companyId).map((p) => <option key={p.id} value={p.id}>{p.code} · {p.name}</option>)}
            </Select>
          </Field>
          <Field label="Order date" error={err('orderDate')}><Input type="date" required value={form.orderDate} onChange={(e) => setForm({ ...form, orderDate: e.target.value })} /></Field>
          <Field label="Valid from" error={err('validFrom')}><Input type="date" value={form.validFrom ?? ''} onChange={(e) => setForm({ ...form, validFrom: e.target.value || null })} /></Field>
          <Field label="Valid to" error={err('validTo')}><Input type="date" value={form.validTo ?? ''} onChange={(e) => setForm({ ...form, validTo: e.target.value || null })} /></Field>
          <Field label="Approved value (before tax)" error={err('approvedValue')} hint="Blank uses the total of the lines">
            <Input type="number" step="any" min="0" value={form.approvedValue ?? ''} onChange={(e) => setForm({ ...form, approvedValue: e.target.value === '' ? null : Number(e.target.value) })} />
          </Field>
          <label className="flex items-center gap-2 self-end pb-2 text-sm">
            <input type="checkbox" checked={form.enforceValue} onChange={(e) => setForm({ ...form, enforceValue: e.target.checked })} /> Block billing beyond this value
          </label>
          <Field label="Remarks" error={err('remarks')} className="sm:col-span-2"><Input value={form.remarks ?? ''} onChange={(e) => setForm({ ...form, remarks: e.target.value || null })} /></Field>
        </fieldset>

        <fieldset disabled={!editable} className="border-t border-slate-200 pt-4">
          <legend className="mb-2 text-sm font-medium text-slate-700">Scope (optional)</legend>
          <div className="space-y-2">
            {lines.map((l, i) => (
              <div key={i} className="grid grid-cols-[1fr_80px_110px_auto] gap-2">
                <Input aria-label={`Scope ${i + 1} description`} placeholder="Description" value={l.description} onChange={(e) => setLines(lines.map((x, j) => (j === i ? { ...x, description: e.target.value } : x)))} />
                <Input aria-label={`Scope ${i + 1} quantity`} type="number" step="any" placeholder="Qty" value={l.quantity} onChange={(e) => setLines(lines.map((x, j) => (j === i ? { ...x, quantity: Number(e.target.value) } : x)))} />
                <Input aria-label={`Scope ${i + 1} rate`} type="number" step="any" placeholder="Rate" value={l.rate} onChange={(e) => setLines(lines.map((x, j) => (j === i ? { ...x, rate: Number(e.target.value) } : x)))} />
                <Button type="button" variant="ghost" aria-label={`Remove scope ${i + 1}`} onClick={() => setLines(lines.filter((_, j) => j !== i))}>✕</Button>
              </div>
            ))}
            {editable && <Button type="button" variant="secondary" onClick={() => setLines([...lines, { materialId: null, serviceId: null, description: '', uomId: null, quantity: 1, rate: 0 }])}>Add scope line</Button>}
          </div>
          {save.problem?.errors && Object.keys(save.problem.errors).some((k) => k.startsWith('lines')) && <div className="mt-2"><Alert>{Object.entries(save.problem.errors).filter(([k]) => k.startsWith('lines')).map(([, v]) => v.join(' ')).join(' ')}</Alert></div>}
        </fieldset>

        {order && <Attachments entityType="CustomerOrder" entityId={order.id} canEdit={editable} />}

        {order && order.status <= 2 && can('sales.orders.manage') && (
          <div className="flex items-end gap-2 border-t border-slate-200 pt-4">
            <Field label="Reason (to cancel)" className="flex-1"><Input value={reason} onChange={(e) => setReason(e.target.value)} /></Field>
            {order.status === 2 && <Button type="button" variant="secondary" onClick={() => save.mutate('close')}>Close order</Button>}
            <Button type="button" variant="ghost" disabled={!reason.trim()} onClick={() => save.mutate('cancel')}>Cancel order</Button>
          </div>
        )}
        <div className="flex justify-between gap-2">
          {order ? <Link to={`/sales/invoices/new`} className="self-center text-sm text-brand-700 hover:underline">New invoice →</Link> : <span />}
          <div className="flex gap-2">
            {editable && <Button type="submit" variant="secondary" disabled={save.isPending}>Save</Button>}
            {editable && (!order || order.status === 1) && <Button type="button" disabled={save.isPending} onClick={() => save.mutate('activate')}>Save and activate</Button>}
          </div>
        </div>
      </form>
    </Modal>
  )
}
