import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { api, json } from '../../lib/api'
import { useAccess } from '../../lib/access'
import { useList } from '../../lib/options'
import { useSave } from '../../lib/useSave'
import { date, today } from '../../lib/format'
import { DataTable } from '../../components/DataTable'
import { Alert, Button, Card, Field, IconButton, Input, PageHeader, Select } from '../../components/ui'

type Entry = { id: string; employeeId: string; employeeName: string; projectId: string; projectCode: string; workDate: string; hours: number; description: string | null }
type Me = { id: string; code: string; name: string }
type Line = { projectId: string; workDate: string; hours: number | null; description: string | null }

const monday = () => {
  const d = new Date()
  d.setDate(d.getDate() - ((d.getDay() + 6) % 7))
  return d.toLocaleDateString('en-CA')
}
const addDays = (iso: string, n: number) => {
  const d = new Date(`${iso}T00:00:00`)
  d.setDate(d.getDate() + n)
  return d.toLocaleDateString('en-CA')
}

/** Book hours to projects. Employees book their own; employees.manage can book for anyone. */
export function TimesheetsPage() {
  const { can } = useAccess()
  const manage = can('employees.manage')
  const me = useQuery({ queryKey: ['employees', 'me'], queryFn: async () => (await api<Me | undefined>('/employees/me')) ?? null }).data
  const employees = useList('/employees', manage)
  const projects = useList('/projects')
  const [employeeId, setEmployeeId] = useState('')
  const who = employeeId || me?.id || ''
  const [week, setWeek] = useState(monday())
  const entries = useQuery({
    queryKey: ['/timesheets', who, week], enabled: !!who,
    queryFn: () => api<Entry[]>(`/timesheets?employeeId=${who}&from=${week}&to=${addDays(week, 6)}`),
  })
  const [lines, setLines] = useState<Line[]>([{ projectId: '', workDate: today(), hours: null, description: null }])
  const save = useSave(() => api('/timesheets', json({ employeeId: who, entries: lines.filter((l) => l.projectId && l.hours) })), [['/timesheets']],
    () => setLines([{ projectId: lines[0].projectId, workDate: lines[0].workDate, hours: null, description: null }]))
  const remove = useSave((id: string) => api(`/timesheets/${id}`, { method: 'DELETE' }), [['/timesheets']])
  const total = entries.data?.reduce((s, e) => s + e.hours, 0) ?? 0
  const setLine = (i: number, patch: Partial<Line>) => setLines(lines.map((l, j) => (j === i ? { ...l, ...patch } : l)))

  return (
    <div className="space-y-6">
      <PageHeader title="Timesheets" />
      {!who && !manage && <Alert>Your sign-in is not linked to an employee record yet. Ask an admin to link it on the employee.</Alert>}
      <div className="filter-bar">
        {manage && (
          <Field label="Employee">
            <Select className="w-56" value={who} onChange={(e) => setEmployeeId(e.target.value)}>
              <option value="">Select…</option>
              {employees.map((x) => <option key={x.id} value={x.id}>{x.code} · {x.name}</option>)}
            </Select>
          </Field>
        )}
        <div className="flex flex-wrap items-center gap-2">
          <Button type="button" variant="secondary" onClick={() => setWeek(addDays(week, -7))}>Previous week</Button>
          <span className="px-1 text-sm whitespace-nowrap max-sm:order-first max-sm:w-full font-medium tabular-nums">{date(week)} to {date(addDays(week, 6))}</span>
          <Button type="button" variant="secondary" onClick={() => setWeek(addDays(week, 7))}>Next week</Button>
        </div>
      </div>

      {who && (
        <Card title="Book hours">
          <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate(undefined) }}>
            {lines.map((l, i) => (
              <div key={i} className="flex flex-wrap items-center gap-2">
                <Select aria-label={`Entry ${i + 1} project`} className="w-56" value={l.projectId} onChange={(e) => setLine(i, { projectId: e.target.value })}>
                  <option value="">Project…</option>
                  {projects.map((p) => <option key={p.id} value={p.id}>{p.code} · {p.name}</option>)}
                </Select>
                <Input aria-label={`Entry ${i + 1} date`} type="date" className="w-40" value={l.workDate} onChange={(e) => setLine(i, { workDate: e.target.value })} />
                <Input aria-label={`Entry ${i + 1} hours`} type="number" min="0" max="24" step="0.25" placeholder="Hours" className="w-24" value={l.hours ?? ''} onChange={(e) => setLine(i, { hours: e.target.value === '' ? null : Number(e.target.value) })} />
                <Input aria-label={`Entry ${i + 1} work done`} placeholder="Work done" className="w-64" value={l.description ?? ''} onChange={(e) => setLine(i, { description: e.target.value || null })} />
                {lines.length > 1 && <IconButton icon="trash" label={`Remove entry ${i + 1}`} onClick={() => setLines(lines.filter((_, j) => j !== i))} />}
              </div>
            ))}
            {save.problem && <Alert>{save.problem.errors ? Object.values(save.problem.errors).flat().join(' ') : save.problem.title}</Alert>}
            <div className="flex gap-2">
              <Button type="button" variant="secondary" onClick={() => setLines([...lines, { projectId: lines.at(-1)!.projectId, workDate: addDays(lines.at(-1)!.workDate, 1), hours: null, description: null }])}>Add row</Button>
              <Button type="submit" disabled={save.isPending}>Save hours</Button>
            </div>
          </form>
        </Card>
      )}

      {who && (
        <Card title={`${total} ${total === 1 ? 'hour' : 'hours'} this week`}>
          <DataTable
            rows={entries.data}
            loading={entries.isLoading} error={entries.isError}
            empty="No hours booked this week."
            columns={[
              { header: 'Date', cell: (e) => date(e.workDate), className: 'whitespace-nowrap' },
              { header: 'Project', cell: (e) => e.projectCode },
              { header: 'Hours', cell: (e) => e.hours, className: 'text-right' },
              { header: 'Work done', cell: (e) => e.description ?? '–', className: 'hidden md:table-cell' },
              { header: '', cell: (e) => <IconButton icon="trash" label={`Remove ${e.hours} hours on ${date(e.workDate)}`} onClick={() => remove.mutate(e.id)} />, className: 'text-right' },
            ]}
          />
        </Card>
      )}
    </div>
  )
}
