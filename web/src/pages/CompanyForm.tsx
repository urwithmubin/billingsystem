import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { ApiError, api, json, type Problem } from '../lib/api'
import type { Company, Currency } from '../lib/types'
import { Alert, Button, DialogFooter, Field, Input, Select, fieldErrors } from '../components/ui'

type Props = { company?: Company; onSaved: (company: Company) => void }

export function CompanyForm({ company, onSaved }: Props) {
  const queryClient = useQueryClient()
  const currencies = useQuery({ queryKey: ['currencies'], queryFn: () => api<Currency[]>('/currencies'), staleTime: Infinity })
  const [form, setForm] = useState({
    code: company?.code ?? '',
    legalName: company?.legalName ?? '',
    tradeName: company?.tradeName ?? '',
    taxRegistrationNo: company?.taxRegistrationNo ?? '',
    pan: company?.pan ?? '',
    baseCurrencyId: company?.baseCurrencyId ?? '',
    timeZone: company?.timeZone ?? 'Asia/Kolkata',
    email: company?.email ?? '',
    phone: company?.phone ?? '',
    line1: company?.address.line1 ?? '',
    line2: company?.address.line2 ?? '',
    postalCode: company?.address.postalCode ?? '',
    city: company?.address.city ?? '',
    state: company?.address.state ?? '',
    country: company?.address.country ?? 'IN',
    active: company ? company.status === 1 : true,
  })
  const [problem, setProblem] = useState<Problem | null>(null)

  const baseCurrencyId = form.baseCurrencyId || currencies.data?.find((c) => c.code === 'INR')?.id || ''

  const save = useMutation({
    mutationFn: () => {
      const body = {
        ...form,
        baseCurrencyId,
        status: form.active ? 1 : 2,
        address: { line1: form.line1 || null, line2: form.line2 || null, city: form.city, state: form.state, postalCode: form.postalCode || null, country: form.country || null },
        rowVersion: company?.rowVersion,
      }
      return company ? api<Company>(`/companies/${company.id}`, json(body, 'PUT')) : api<Company>('/companies', json(body))
    },
    onSuccess: (saved) => {
      queryClient.invalidateQueries({ queryKey: ['companies'] })
      onSaved(saved)
    },
    onError: (err) => setProblem(err instanceof ApiError ? err.problem : { title: 'Could not save.' }),
  })

  function submit(e: FormEvent) {
    e.preventDefault()
    setProblem(null)
    save.mutate()
  }

  const set = (key: keyof typeof form) => (e: React.ChangeEvent<HTMLInputElement | HTMLSelectElement>) => setForm({ ...form, [key]: e.target.value })
  const err = (field: string) => fieldErrors(problem?.errors, field)

  return (
    <form onSubmit={submit} className="space-y-4">
      {problem && !problem.errors && <Alert>{problem.title}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Code" error={err('code')} hint="Short unique code, e.g. ACME">
          <Input value={form.code} onChange={set('code')} required maxLength={30} />
        </Field>
        <Field label="Base currency" error={err('baseCurrencyId')}>
          <Select value={baseCurrencyId} onChange={set('baseCurrencyId')} required>
            {currencies.data?.map((c) => <option key={c.id} value={c.id}>{c.code} · {c.name}</option>)}
          </Select>
        </Field>
        <Field label="Legal name" error={err('legalName')} className="sm:col-span-2">
          <Input value={form.legalName} onChange={set('legalName')} required maxLength={200} />
        </Field>
        <Field label="Trade name" error={err('tradeName')}>
          <Input value={form.tradeName} onChange={set('tradeName')} maxLength={200} />
        </Field>
        <Field label="GSTIN / tax registration" error={err('taxRegistrationNo')}>
          <Input value={form.taxRegistrationNo} onChange={set('taxRegistrationNo')} maxLength={30} />
        </Field>
        <Field label="PAN" error={err('pan')}>
          <Input value={form.pan} onChange={set('pan')} maxLength={20} />
        </Field>
        <Field label="Time zone" error={err('timeZone')}>
          <Input value={form.timeZone} onChange={set('timeZone')} />
        </Field>
        <Field label="Email" error={err('email')}>
          <Input type="email" value={form.email} onChange={set('email')} />
        </Field>
        <Field label="Phone" error={err('phone')}>
          <Input value={form.phone} onChange={set('phone')} />
        </Field>
        <Field label="Address line 1" className="sm:col-span-2" hint="Printed at the top of invoices and other documents">
          <Input value={form.line1} onChange={set('line1')} maxLength={200} />
        </Field>
        <Field label="Address line 2" className="sm:col-span-2">
          <Input value={form.line2} onChange={set('line2')} maxLength={200} />
        </Field>
        <Field label="City">
          <Input value={form.city} onChange={set('city')} />
        </Field>
        <Field label="State">
          <Input value={form.state} onChange={set('state')} />
        </Field>
        <Field label="PIN code">
          <Input value={form.postalCode} onChange={set('postalCode')} maxLength={20} />
        </Field>
        <Field label="Country" error={err('address.country')} hint="2-letter code">
          <Input value={form.country} onChange={set('country')} maxLength={2} />
        </Field>
        <label className="flex items-center gap-2 self-end pb-2 text-sm">
          <input type="checkbox" checked={form.active} onChange={(e) => setForm({ ...form, active: e.target.checked })} />
          Active
        </label>
      </div>
      <DialogFooter>
        <Button type="submit" disabled={save.isPending}>{save.isPending ? 'Saving…' : 'Save company'}</Button>
      </DialogFooter>
    </form>
  )
}
