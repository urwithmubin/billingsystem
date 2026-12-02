import { useQuery } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom'
import { api, json } from '../../lib/api'
import type { Paged } from '../../lib/types'
import { useAccess } from '../../lib/access'
import { date, money, today } from '../../lib/format'
import { DocumentStatus } from '../../components/DocumentStatus'
import { Button, Card, Field, Input, Select } from '../../components/ui'
import { claimKinds, claimStatuses, type Advance, type ClaimSummary, type Travel } from './claimTypes'
import { ClaimFooter, ClaimToolbar, useClaim } from './ClaimWorkflow'
import { PartyFields, useParties } from './ClaimParties'

const kind = claimKinds.advances

export function AdvancePage() {
  const { id } = useParams()
  const advance = useQuery({ queryKey: [kind.api, id], queryFn: () => api<Advance>(`${kind.api}/${id}`), enabled: !!id })
  if (id && !advance.data) return <p className="text-sm text-slate-500">{advance.isError ? 'This advance could not be loaded.' : 'Loading…'}</p>
  return <Editor key={advance.data?.header.rowVersion ?? 'new'} advance={advance.data ?? null} />
}

function Editor({ advance }: { advance: Advance | null }) {
  const { can } = useAccess()
  const navigate = useNavigate()
  const [params] = useSearchParams()
  const h = advance?.header
  const [form, setForm] = useState(() => ({
    documentDate: h?.documentDate ?? today(), companyId: h?.companyId ?? '', employeeId: h?.employeeId ?? null, projectId: h?.projectId ?? null,
    travelRequestId: advance?.travelRequestId ?? params.get('travelRequestId'), purpose: advance?.purpose ?? '', amount: advance?.amount ?? null as number | null,
    requiredBy: advance?.requiredBy ?? null, remarks: h?.remarks ?? null,
  }))
  const fromTravel = useQuery({
    queryKey: ['/travel-requests', params.get('travelRequestId')], enabled: !advance && !!params.get('travelRequestId'),
    queryFn: () => api<Travel>(`/travel-requests/${params.get('travelRequestId')}`),
  }).data?.header
  const parties = useParties({ ...form, employeeId: form.employeeId ?? fromTravel?.employeeId ?? null, projectId: form.projectId ?? fromTravel?.projectId ?? null })
  const projectId = form.projectId ?? (advance ? null : fromTravel?.projectId ?? null)
  const trips = useQuery({
    queryKey: ['/travel-requests', 'approved', parties.employeeId], enabled: !!parties.employeeId,
    queryFn: () => api<Paged<ClaimSummary>>(`/travel-requests?employeeId=${parties.employeeId}&pageSize=50`),
  }).data?.items.filter((t) => t.status === 3 || t.status === 7 || t.id === form.travelRequestId) ?? []
  const status = h?.status ?? 1
  const editable = status === 1 && can('expenses.manage')
  const claim = useClaim<Advance>(kind, advance, editable ? () => api<Advance>(advance ? `${kind.api}/${h!.id}` : kind.api, json({
    ...form, companyId: parties.companyId, employeeId: parties.employeeId, projectId, amount: form.amount ?? 0, rowVersion: h?.rowVersion,
  }, advance ? 'PUT' : 'POST')) : null)
  const { save, err } = claim

  function submit(e: FormEvent) {
    e.preventDefault()
    save.mutate({ action: null })
  }

  return (
    <form onSubmit={submit} className="space-y-6">
      <ClaimToolbar kind={kind} doc={advance} claim={claim} editable={editable} canPay canSettle
        subtitle={advance ? `${h?.employeeName} · ₹${money(advance.amount)} · ${advance.purpose}` : undefined}
        inlineFields={['companyId', 'employeeId', 'projectId', 'documentDate', 'purpose', 'amount', 'travelRequestId', 'requiredBy']}
        extraButtons={advance && status === 5 && can('expenses.manage') && (
          <Button type="button" variant="secondary" onClick={() => navigate(`/expenses/new?advanceId=${advance.header.id}`)}>Add expense against it</Button>
        )} />

      <Card title="Advance">
        <fieldset disabled={!editable} className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
          <PartyFields form={{ ...form, projectId }} setForm={setForm} parties={parties} err={err} />
          <Field label="Purpose" error={err('purpose')} className="sm:col-span-2"><Input required value={form.purpose} onChange={(e) => setForm({ ...form, purpose: e.target.value })} /></Field>
          <Field label="Amount" error={err('amount')}>
            <Input type="number" min="0" step="any" required value={form.amount ?? ''} onChange={(e) => setForm({ ...form, amount: e.target.value === '' ? null : Number(e.target.value) })} />
          </Field>
          <Field label="Needed by" error={err('requiredBy')}><Input type="date" value={form.requiredBy ?? ''} onChange={(e) => setForm({ ...form, requiredBy: e.target.value || null })} /></Field>
          <Field label="For travel request" error={err('travelRequestId')}>
            <Select value={form.travelRequestId ?? ''} onChange={(e) => setForm({ ...form, travelRequestId: e.target.value || null })}>
              <option value="">{advance?.travelRequestNo ?? '–'}</option>
              {trips.filter((t) => t.id !== advance?.travelRequestId).map((t) => <option key={t.id} value={t.id}>{t.documentNo} · {t.title}</option>)}
            </Select>
          </Field>
          <Field label="Remarks" className="sm:col-span-2"><Input value={form.remarks ?? ''} onChange={(e) => setForm({ ...form, remarks: e.target.value || null })} /></Field>
        </fieldset>
      </Card>

      {advance && status >= 5 && (
        <Card title={status === 6 ? `Settled on ${date(advance.settledOn)}` : 'Expenses against this advance'}>
          {advance.expenses.length === 0 ? <p className="text-sm text-slate-500">No expenses yet. The employee adds expenses and picks this advance on them.</p> : (
            <ul className="divide-y divide-slate-100 text-sm">
              {advance.expenses.map((e) => (
                <li key={e.expenseId} className="flex items-center justify-between gap-3 py-2">
                  <Link className="text-brand-700 hover:underline" to={`/expenses/${e.expenseId}`}>{e.expenseNo ?? 'Draft'}</Link>
                  <span className="text-slate-500">{date(e.expenseDate)}</span>
                  <DocumentStatus status={e.status} labels={claimStatuses} />
                  <span className="tabular-nums">₹{money(e.netTotal)}</span>
                </li>
              ))}
            </ul>
          )}
          {status === 6 && (
            <dl className="mt-4 space-y-1 border-t border-slate-100 pt-3 text-sm">
              <div className="flex justify-between"><dt>Advance</dt><dd>₹{money(advance.amount)}</dd></div>
              <div className="flex justify-between"><dt>Expenses adjusted</dt><dd>₹{money(advance.settledExpenses)}</dd></div>
              {advance.refundAmount > 0 && <div className="flex justify-between font-medium"><dt>Refunded by employee</dt><dd>₹{money(advance.refundAmount)} · {advance.refundReference}</dd></div>}
              {advance.additionalAmount > 0 && (
                <div className="flex justify-between font-medium">
                  <dt>Payable to employee</dt>
                  <dd>₹{money(advance.additionalAmount)} · <Link className="text-brand-700 hover:underline" to={`/reimbursements/${advance.reimbursementId}`}>{advance.reimbursementNo}</Link></dd>
                </div>
              )}
            </dl>
          )}
        </Card>
      )}

      <ClaimFooter kind={kind} doc={advance} />
    </form>
  )
}
