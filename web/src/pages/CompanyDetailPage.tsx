import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { useParams } from 'react-router-dom'
import { ApiError, api, json, type Problem } from '../lib/api'
import type { Branch, Company, FinancialYear } from '../lib/types'
import { Button, Card, Field, Input, PageHeader, PageState, StatusBadge, fieldErrors } from '../components/ui'
import { useAccess } from '../lib/access'
import { BankAccounts } from './CompanyBankAccounts'
import { CompanyForm } from './CompanyForm'
import { CompanyLogoCard } from './CompanyLogoCard'

export function CompanyDetailPage() {
  const { id = '' } = useParams()
  const canEdit = useAccess().can('setup.companies.manage')
  const company = useQuery({ queryKey: ['companies', 'detail', id], queryFn: () => api<Company>(`/companies/${id}`) })

  if (!company.data) return <PageState error={company.isError && 'Company not found.'} />

  return (
    <div className="space-y-6">
      <PageHeader sticky back={{ to: '/companies', label: 'Companies' }} title={company.data.legalName} />
      <Card title="Company details">
        <CompanyForm key={company.data.rowVersion} company={company.data} onSaved={() => company.refetch()} />
      </Card>
      <CompanyLogoCard companyId={id} companyName={company.data.legalName} canEdit={canEdit} />
      <BankAccounts companyId={id} companyName={company.data.legalName} canEdit={canEdit} />
      <div className="grid gap-6 lg:grid-cols-2">
        <Branches companyId={id} />
        <FinancialYears companyId={id} />
      </div>
    </div>
  )
}

function useCreate<T>(path: string, queryKey: unknown[], reset: () => void) {
  const queryClient = useQueryClient()
  const [problem, setProblem] = useState<Problem | null>(null)
  const mutation = useMutation({
    mutationFn: (body: T) => api(path, json(body)),
    onSuccess: () => {
      setProblem(null)
      reset()
      queryClient.invalidateQueries({ queryKey })
      queryClient.invalidateQueries({ queryKey: ['companies'] })
    },
    onError: (err) => setProblem(err instanceof ApiError ? err.problem : { title: 'Could not save.' }),
  })
  return { mutation, problem }
}

function Branches({ companyId }: { companyId: string }) {
  const key = ['branches', companyId]
  const branches = useQuery({ queryKey: key, queryFn: () => api<Branch[]>(`/companies/${companyId}/branches`) })
  const [form, setForm] = useState({ code: '', name: '' })
  const { mutation, problem } = useCreate(`/companies/${companyId}/branches`, key, () => setForm({ code: '', name: '' }))

  function submit(e: FormEvent) {
    e.preventDefault()
    mutation.mutate(form)
  }

  return (
    <Card title="Branches">
      <ul className="divide-y divide-rule text-sm">
        {branches.data?.map((b) => (
          <li key={b.id} className="flex items-center justify-between py-2">
            <span><span className="mr-2 font-medium">{b.code}</span>{b.name}</span>
            <StatusBadge active={b.status === 1} />
          </li>
        ))}
        {branches.data?.length === 0 && <li className="py-2 text-muted">No branches yet.</li>}
      </ul>
      <form onSubmit={submit} className="mt-4 grid grid-cols-[minmax(0,1fr)_minmax(0,2fr)] items-end gap-2">
        <Field label="Code" error={fieldErrors(problem?.errors, 'code')}><Input value={form.code} onChange={(e) => setForm({ ...form, code: e.target.value })} required /></Field>
        <Field label="Name" error={fieldErrors(problem?.errors, 'name')}><Input value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} required /></Field>
        <Button type="submit" disabled={mutation.isPending} variant="secondary" className="col-span-2 justify-self-end">Add branch</Button>
      </form>
    </Card>
  )
}

function FinancialYears({ companyId }: { companyId: string }) {
  const key = ['financial-years', companyId]
  const years = useQuery({ queryKey: key, queryFn: () => api<FinancialYear[]>(`/companies/${companyId}/financial-years`) })
  const [form, setForm] = useState({ code: '', startDate: '', endDate: '' })
  const { mutation, problem } = useCreate(`/companies/${companyId}/financial-years`, key, () => setForm({ code: '', startDate: '', endDate: '' }))

  function submit(e: FormEvent) {
    e.preventDefault()
    mutation.mutate(form)
  }

  return (
    <Card title="Financial years">
      <ul className="divide-y divide-rule text-sm">
        {years.data?.map((y) => (
          <li key={y.id} className="flex items-center justify-between py-2">
            <span className="font-medium">{y.code}</span>
            <span className="text-muted tabular-nums">{y.startDate} to {y.endDate}{y.isClosed && ' (closed)'}</span>
          </li>
        ))}
        {years.data?.length === 0 && <li className="py-2 text-muted">No financial years yet.</li>}
      </ul>
      <form onSubmit={submit} className="mt-4 grid grid-cols-2 items-end gap-2 sm:grid-cols-3">
        <Field label="Code" error={fieldErrors(problem?.errors, 'code')} className="col-span-2 sm:col-span-1"><Input placeholder="2027-28" value={form.code} onChange={(e) => setForm({ ...form, code: e.target.value })} required /></Field>
        <Field label="Start" error={fieldErrors(problem?.errors, 'startDate')}><Input type="date" value={form.startDate} onChange={(e) => setForm({ ...form, startDate: e.target.value })} required /></Field>
        <Field label="End" error={fieldErrors(problem?.errors, 'endDate')}><Input type="date" value={form.endDate} onChange={(e) => setForm({ ...form, endDate: e.target.value })} required /></Field>
        <Button type="submit" disabled={mutation.isPending} variant="secondary" className="col-span-2 justify-self-end sm:col-span-3">Add financial year</Button>
      </form>
    </Card>
  )
}
