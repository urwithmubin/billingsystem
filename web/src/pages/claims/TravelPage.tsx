import { useQuery } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { useNavigate, useParams } from 'react-router-dom'
import { api, json } from '../../lib/api'
import { useAccess } from '../../lib/access'
import { money, today } from '../../lib/format'
import { Button, Card, Field, Input } from '../../components/ui'
import { claimKinds, type Travel } from './claimTypes'
import { ClaimFooter, ClaimToolbar, useClaim } from './ClaimWorkflow'
import { PartyFields, useParties } from './ClaimParties'

const kind = claimKinds.travel

export function TravelPage() {
  const { id } = useParams()
  const travel = useQuery({ queryKey: [kind.api, id], queryFn: () => api<Travel>(`${kind.api}/${id}`), enabled: !!id })
  if (id && !travel.data) return <p className="text-sm text-slate-500">{travel.isError ? 'This travel request could not be loaded.' : 'Loading…'}</p>
  return <Editor key={travel.data?.header.rowVersion ?? 'new'} travel={travel.data ?? null} />
}

function Editor({ travel }: { travel: Travel | null }) {
  const { can } = useAccess()
  const navigate = useNavigate()
  const h = travel?.header
  const [form, setForm] = useState(() => ({
    documentDate: h?.documentDate ?? today(), companyId: h?.companyId ?? '', employeeId: h?.employeeId ?? null, projectId: h?.projectId ?? null,
    purpose: travel?.purpose ?? '', fromLocation: travel?.fromLocation ?? '', toLocation: travel?.toLocation ?? '', departOn: travel?.departOn ?? today(),
    returnOn: travel?.returnOn ?? today(), estimatedCost: travel?.estimatedCost ?? null as number | null, remarks: h?.remarks ?? null,
  }))
  const parties = useParties(form)
  const status = h?.status ?? 1
  const editable = status === 1 && can('expenses.manage')
  const claim = useClaim<Travel>(kind, travel, editable ? () => api<Travel>(travel ? `${kind.api}/${h!.id}` : kind.api, json({
    ...form, companyId: parties.companyId, employeeId: parties.employeeId, estimatedCost: form.estimatedCost ?? 0, rowVersion: h?.rowVersion,
  }, travel ? 'PUT' : 'POST')) : null)
  const { save, err } = claim

  function submit(e: FormEvent) {
    e.preventDefault()
    save.mutate({ action: null })
  }

  return (
    <form onSubmit={submit} className="space-y-6">
      <ClaimToolbar kind={kind} doc={travel} claim={claim} editable={editable}
        subtitle={travel ? `${h?.employeeName} · ${travel.fromLocation} → ${travel.toLocation} · estimate ₹${money(travel.estimatedCost)}` : undefined}
        inlineFields={['companyId', 'employeeId', 'projectId', 'documentDate', 'purpose', 'fromLocation', 'toLocation', 'departOn', 'returnOn', 'estimatedCost']}
        extraButtons={<>
          {travel && (status === 3 || status === 7) && can('expenses.manage') && (
            <Button type="button" variant="secondary" onClick={() => navigate(`/advances/new?travelRequestId=${travel.header.id}`)}>Request advance</Button>
          )}
          {travel && status === 3 && can('expenses.manage', 'expenses.approve') && (
            <Button type="button" variant="secondary" onClick={() => save.mutate({ action: 'complete' })}>Mark completed</Button>
          )}
        </>} />

      <Card title="Trip">
        <fieldset disabled={!editable} className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
          <PartyFields form={form} setForm={setForm} parties={parties} err={err} />
          <Field label="Purpose" error={err('purpose')} className="sm:col-span-2"><Input required value={form.purpose} onChange={(e) => setForm({ ...form, purpose: e.target.value })} /></Field>
          <Field label="From" error={err('fromLocation')}><Input required value={form.fromLocation} onChange={(e) => setForm({ ...form, fromLocation: e.target.value })} /></Field>
          <Field label="To" error={err('toLocation')}><Input required value={form.toLocation} onChange={(e) => setForm({ ...form, toLocation: e.target.value })} /></Field>
          <Field label="Departing" error={err('departOn')}><Input type="date" required value={form.departOn} onChange={(e) => setForm({ ...form, departOn: e.target.value })} /></Field>
          <Field label="Returning" error={err('returnOn')}><Input type="date" required value={form.returnOn} onChange={(e) => setForm({ ...form, returnOn: e.target.value })} /></Field>
          <Field label="Estimated cost" error={err('estimatedCost')}>
            <Input type="number" min="0" step="any" value={form.estimatedCost ?? ''} onChange={(e) => setForm({ ...form, estimatedCost: e.target.value === '' ? null : Number(e.target.value) })} />
          </Field>
          <Field label="Remarks"><Input value={form.remarks ?? ''} onChange={(e) => setForm({ ...form, remarks: e.target.value || null })} /></Field>
        </fieldset>
        {travel && travel.advancedAmount > 0 && <p className="mt-4 text-sm text-slate-600">Advances raised against this trip: ₹{money(travel.advancedAmount)}</p>}
      </Card>

      <ClaimFooter kind={kind} doc={travel} />
    </form>
  )
}
