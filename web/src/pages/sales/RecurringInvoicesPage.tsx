import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { api, json } from '../../lib/api'
import { date, money, today } from '../../lib/format'
import { useSave } from '../../lib/useSave'
import { DataTable } from '../../components/DataTable'
import { Alert, Button, Card, Field, Input, Modal, Select, fieldErrors } from '../../components/ui'

export type Recurring = {
  id: string; name: string; sourceInvoiceId: string; customerName: string; amount: number; frequency: number; startOn: string; nextRunOn: string
  endOn: string | null; dueInDays: number; ownerName: string; isActive: boolean; generatedCount: number; lastRunAt: string | null
  lastInvoiceId: string | null; lastError: string | null; rowVersion: number
}

const frequencies: [number, string][] = [[1, 'Monthly'], [3, 'Quarterly'], [6, 'Every 6 months'], [12, 'Yearly']]
const frequencyLabel = (f: number) => frequencies.find(([v]) => v === f)?.[1] ?? f

export function RecurringInvoicesPage() {
  const navigate = useNavigate()
  const list = useQuery({ queryKey: ['recurring-invoices'], queryFn: () => api<Recurring[]>('/recurring-invoices') })
  const [editing, setEditing] = useState<Recurring | null>(null)
  const run = useSave((id: string) => api<{ invoiceId: string }>(`/recurring-invoices/${id}/run`, { method: 'POST' }), [['recurring-invoices']],
    (r) => navigate(`/sales/invoices/${r.invoiceId}`))

  return (
    <div className="space-y-6">
      <div>
        <h1 className="text-2xl font-semibold text-slate-900">Recurring invoices</h1>
        <p className="mt-1 max-w-3xl text-sm text-slate-600">
          Each schedule creates a draft copy of an invoice on its date (same customer, lines and taxes) and e-mails its owner to review and submit it.
          To add one, open an invoice and choose <strong>Make recurring</strong>. If a run fails, for example because the customer was deactivated, the schedule pauses and the owner is told why.
        </p>
      </div>
      {run.problem && <Alert>{run.problem.title}</Alert>}
      <Card title={list.data ? `${list.data.length} schedule${list.data.length === 1 ? '' : 's'}` : ''}>
        <DataTable
          rows={list.data}
          loading={list.isLoading}
          empty="No recurring invoices yet."
          columns={[
            { header: 'Name', cell: (r) => <span><span className="font-medium">{r.name}</span><span className="block text-xs text-slate-500">{r.customerName}</span></span> },
            { header: 'How often', cell: (r) => frequencyLabel(r.frequency), className: 'hidden md:table-cell' },
            { header: 'Next', cell: (r) => (r.isActive ? date(r.nextRunOn) : '–'), className: 'whitespace-nowrap' },
            { header: 'Ends', cell: (r) => date(r.endOn), className: 'hidden lg:table-cell whitespace-nowrap' },
            { header: 'Created', cell: (r) => r.lastInvoiceId ? <Link className="text-brand-700 hover:underline" to={`/sales/invoices/${r.lastInvoiceId}`}>{r.generatedCount} · latest</Link> : r.generatedCount, className: 'hidden md:table-cell' },
            { header: 'Owner', cell: (r) => r.ownerName, className: 'hidden lg:table-cell' },
            { header: 'Amount', cell: (r) => money(r.amount), className: 'text-right' },
            {
              header: 'Status', cell: (r) => r.isActive
                ? <span className="text-xs font-medium text-green-700">Active</span>
                : <span className="text-xs font-medium text-amber-700" title={r.lastError ?? ''}>Paused{r.lastError ? ': ' + r.lastError : ''}</span>,
            },
            {
              header: '', cell: (r) => (
                <div className="flex justify-end gap-1 whitespace-nowrap">
                  {r.isActive && <Button variant="ghost" disabled={run.isPending} onClick={() => run.mutate(r.id)}>Create now</Button>}
                  <Button variant="ghost" onClick={() => setEditing(r)}>Edit</Button>
                </div>
              ),
            },
          ]}
        />
      </Card>
      {editing && <EditRecurring schedule={editing} onClose={() => setEditing(null)} />}
    </div>
  )
}

function EditRecurring({ schedule, onClose }: { schedule: Recurring; onClose: () => void }) {
  const [form, setForm] = useState({
    name: schedule.name, frequency: schedule.frequency, nextRunOn: schedule.isActive ? schedule.nextRunOn : today(),
    endOn: schedule.endOn ?? '', isActive: schedule.isActive,
  })
  const save = useSave(() => api(`/recurring-invoices/${schedule.id}`, json({ ...form, endOn: form.endOn || null, rowVersion: schedule.rowVersion }, 'PUT')),
    [['recurring-invoices']], onClose)
  const remove = useSave(() => api(`/recurring-invoices/${schedule.id}`, { method: 'DELETE' }), [['recurring-invoices']], onClose)
  const err = (f: string) => fieldErrors(save.problem?.errors, f)
  return (
    <Modal title={`Edit ${schedule.name}`} open onClose={onClose}>
      <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); save.mutate(undefined) }}>
        {save.problem && !save.problem.errors && <Alert>{save.problem.title}</Alert>}
        {schedule.lastError && <Alert>Last run failed: {schedule.lastError}</Alert>}
        <Field label="Name" error={err('name')}><Input value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} required /></Field>
        <div className="grid gap-4 sm:grid-cols-3">
          <Field label="How often" error={err('frequency')}>
            <Select value={form.frequency} onChange={(e) => setForm({ ...form, frequency: Number(e.target.value) })}>
              {frequencies.map(([v, l]) => <option key={v} value={v}>{l}</option>)}
            </Select>
          </Field>
          <Field label="Next invoice date" error={err('nextRunOn')}><Input type="date" value={form.nextRunOn} onChange={(e) => setForm({ ...form, nextRunOn: e.target.value })} required /></Field>
          <Field label="Last date (optional)" error={err('endOn')}><Input type="date" value={form.endOn} onChange={(e) => setForm({ ...form, endOn: e.target.value })} /></Field>
        </div>
        <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={form.isActive} onChange={(e) => setForm({ ...form, isActive: e.target.checked })} /> Active</label>
        {!schedule.isActive && form.isActive && <p className="text-xs text-slate-500">Resuming makes you the owner: invoices will be created with your access.</p>}
        <div className="flex justify-between">
          <Button type="button" variant="ghost" onClick={() => remove.mutate(undefined)}>Delete schedule</Button>
          <Button type="submit" disabled={save.isPending}>Save</Button>
        </div>
      </form>
    </Modal>
  )
}

/** "Make recurring" on an invoice. */
export function MakeRecurringDialog({ invoiceId, customerName, onClose }: { invoiceId: string; customerName: string; onClose: () => void }) {
  const navigate = useNavigate()
  const [form, setForm] = useState({ name: `${customerName} – monthly`, frequency: 1, startOn: today(), endOn: '' })
  const save = useSave(() => api('/recurring-invoices', json({ sourceInvoiceId: invoiceId, ...form, endOn: form.endOn || null })), [['recurring-invoices']],
    () => navigate('/sales/recurring'))
  const err = (f: string) => fieldErrors(save.problem?.errors, f)
  return (
    <Modal title="Make recurring" open onClose={onClose}>
      {/* Rendered inside the invoice form, so no nested <form> here. */}
      <div className="space-y-4">
        <p className="text-sm text-slate-600">A draft copy of this invoice will be created on each date, with the same customer, lines, taxes and payment terms. You will get an e-mail to review and submit it.</p>
        {save.problem && !save.problem.errors && <Alert>{save.problem.title}</Alert>}
        <Field label="Name" error={err('name')}><Input value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} /></Field>
        <div className="grid gap-4 sm:grid-cols-3">
          <Field label="How often" error={err('frequency')}>
            <Select value={form.frequency} onChange={(e) => setForm({ ...form, frequency: Number(e.target.value) })}>
              {frequencies.map(([v, l]) => <option key={v} value={v}>{l}</option>)}
            </Select>
          </Field>
          <Field label="First invoice date" error={err('startOn') ?? err('sourceInvoiceId')}><Input type="date" value={form.startOn} onChange={(e) => setForm({ ...form, startOn: e.target.value })} required /></Field>
          <Field label="Last date (optional)" error={err('endOn')}><Input type="date" value={form.endOn} onChange={(e) => setForm({ ...form, endOn: e.target.value })} /></Field>
        </div>
        <div className="flex justify-end"><Button type="button" disabled={save.isPending} onClick={() => save.mutate(undefined)}>Create schedule</Button></div>
      </div>
    </Modal>
  )
}
