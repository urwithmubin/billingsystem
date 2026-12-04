import { useQuery } from '@tanstack/react-query'
import { api } from '../../lib/api'
import { useList } from '../../lib/options'
import { Field, Input, Select } from '../../components/ui'

type Employee = { id: string; code: string; name: string; companyId: string }
export type Parties = { documentDate: string; companyId: string; employeeId: string | null; projectId: string | null }

/** Employee, company, project and date pickers shared by travel requests and advances. */
/** Employees the user may raise documents for, and their own employee id (the default). */
export function useClaimEmployees() {
  const employees = useQuery({ queryKey: ['claim-employees'], queryFn: () => api<Employee[]>('/claim-employees') }).data ?? []
  const me = useQuery({ queryKey: ['employees', 'me'], queryFn: async () => (await api<{ id: string } | undefined>('/employees/me')) ?? null, staleTime: 60_000 }).data
  return { employees, meId: me?.id ?? null }
}

export function useParties(form: Parties) {
  const companies = useList('/companies')
  const projects = useList('/projects')
  const { employees, meId } = useClaimEmployees()
  const employee = employees.find((e) => e.id === (form.employeeId ?? meId)) ?? (employees.length === 1 ? employees[0] : undefined)
  const employeeId = employee?.id ?? form.employeeId
  const companyId = form.companyId || employee?.companyId || (companies.length === 1 ? companies[0].id : '')
  return { companies, projects, employees, employeeId, companyId }
}

export function PartyFields<T extends Parties>({ form, setForm, parties, err }: {
  form: T; setForm: (f: T) => void; parties: ReturnType<typeof useParties>; err: (name: string) => string[] | undefined
}) {
  const { companies, projects, employees, employeeId, companyId } = parties
  return (
    <>
      <Field label="Employee" error={err('employeeId')} hint={employees.length === 0 ? 'Your sign-in is not linked to an employee yet. Ask an admin.' : undefined}>
        <Select required value={employeeId ?? ''} onChange={(e) => setForm({ ...form, employeeId: e.target.value || null })}>
          <option value="">Select…</option>
          {employees.map((x) => <option key={x.id} value={x.id}>{x.code} · {x.name}</option>)}
        </Select>
      </Field>
      <Field label="Company" error={err('companyId')}>
        <Select required value={companyId} onChange={(e) => setForm({ ...form, companyId: e.target.value, projectId: null })}>
          <option value="">Select…</option>
          {companies.map((c) => <option key={c.id} value={c.id}>{c.code} · {c.legalName}</option>)}
        </Select>
      </Field>
      <Field label="Project" error={err('projectId')}>
        <Select value={form.projectId ?? ''} onChange={(e) => setForm({ ...form, projectId: e.target.value || null })}>
          <option value="">–</option>
          {projects.filter((p) => !companyId || p.companyId === companyId).map((p) => <option key={p.id} value={p.id}>{p.code} · {p.name}</option>)}
        </Select>
      </Field>
      <Field label="Date" error={err('documentDate')}>
        <Input type="date" required value={form.documentDate} onChange={(e) => setForm({ ...form, documentDate: e.target.value })} />
      </Field>
    </>
  )
}
