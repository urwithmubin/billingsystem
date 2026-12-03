import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { api, json } from '../../lib/api'
import type { Paged } from '../../lib/types'
import { useSave } from '../../lib/useSave'
import { useList } from '../../lib/options'
import { Alert, Button, Card, Input, Select } from '../../components/ui'

type Level = { level: number; name: string; minAmount: number; roleId: string | null; userId: string | null; department: string | null; projectId: string | null }
const kinds = [['Invoice', 'Invoices'], ['Expense', 'Expenses'], ['TravelRequest', 'Travel requests'], ['Advance', 'Advances'], ['Reimbursement', 'Reimbursements']] as const

export function ApprovalLevelsPage() {
  const [kind, setKind] = useState<string>('Invoice')
  const levels = useQuery({ queryKey: ['approval-levels', kind], queryFn: () => api<Level[]>(`/approval-levels/${kind}`) })
  return (
    <div className="space-y-6">
      <h1 className="text-2xl font-semibold text-slate-900">Approval levels</h1>
      <p className="max-w-3xl text-sm text-slate-600">
        Each document goes through every level whose minimum amount it reaches, in order. Pick who approves at each level by role or by user.
        A rule can be limited to one department or project: at each level the most specific matching rule is used (project, then department, then the general rule),
        so keep a general rule as the fallback. Expenses and claims use the employee's department; invoices use their project's department.
        With no rules set, or none that match, one approval by anyone holding the approve permission is needed. People cannot approve what they submitted (tenant admins excepted).
      </p>
      <div className="flex flex-wrap gap-2">
        {kinds.map(([k, label]) => <Button key={k} variant={k === kind ? 'primary' : 'secondary'} onClick={() => setKind(k)}>{label}</Button>)}
      </div>
      {levels.data && <LevelsEditor key={kind} kind={kind} initial={levels.data} />}
    </div>
  )
}

function LevelsEditor({ kind, initial }: { kind: string; initial: Level[] }) {
  const [rows, setRows] = useState<Level[]>(initial)
  const roles = useQuery({ queryKey: ['/roles'], queryFn: () => api<{ id: string; name: string }[] | Paged<{ id: string; name: string }>>('/roles') }).data
  const users = useQuery({ queryKey: ['/users', 'all'], queryFn: () => api<Paged<{ id: string; displayName: string; email: string }>>('/users?pageSize=200') }).data?.items ?? []
  const projects = useList('/projects')
  const employees = useList('/employees')
  const departments = [...new Set([...projects, ...employees].map((x) => x.department as string | null).filter((d): d is string => !!d))].sort()
  const roleList = Array.isArray(roles) ? roles : roles?.items ?? []
  const save = useSave(() => api(`/approval-levels/${kind}`, json(rows.map((r) => ({ ...r, department: r.department?.trim() || null })), 'PUT')), [['approval-levels', kind]])
  const update = (i: number, patch: Partial<Level>) => setRows(rows.map((r, j) => (j === i ? { ...r, ...patch } : r)))

  return (
    <Card title="Rules" actions={<Button disabled={save.isPending} onClick={() => save.mutate(undefined)}>Save rules</Button>}>
      {save.problem && <div className="mb-3"><Alert>{save.problem.errors ? Object.values(save.problem.errors).flat().join(' ') : save.problem.title}</Alert></div>}
      {save.isSuccess && <p className="mb-3 text-sm text-green-700">Saved.</p>}
      <datalist id="departments">{departments.map((d) => <option key={d} value={d} />)}</datalist>
      <div className="space-y-2">
        {rows.length === 0 && <p className="text-sm text-slate-500">No rules: one approval by a holder of the approve permission.</p>}
        {rows.length > 0 && (
          <div className="hidden gap-2 text-xs font-medium uppercase tracking-wide text-slate-500 lg:grid lg:grid-cols-[60px_1fr_150px_170px_130px_1fr_auto]">
            <span>Level</span><span>Name</span><span>Department</span><span>Project</span><span>From amount</span><span>Approver</span><span />
          </div>
        )}
        {rows.map((r, i) => (
          <div key={i} className="grid gap-2 sm:grid-cols-2 lg:grid-cols-[60px_1fr_150px_170px_130px_1fr_auto]">
            <Input aria-label={`Rule ${i + 1} level`} type="number" min="1" max="5" value={r.level} onChange={(e) => update(i, { level: Number(e.target.value) })} />
            <Input aria-label={`Rule ${i + 1} name`} placeholder="Name, e.g. Finance head" value={r.name} onChange={(e) => update(i, { name: e.target.value })} />
            <Input aria-label={`Rule ${i + 1} department`} list="departments" placeholder="Any department" value={r.department ?? ''} onChange={(e) => update(i, { department: e.target.value || null })} />
            <Select aria-label={`Rule ${i + 1} project`} value={r.projectId ?? ''} onChange={(e) => update(i, { projectId: e.target.value || null })}>
              <option value="">Any project</option>
              {projects.map((p) => <option key={p.id} value={p.id}>{p.code} · {p.name}</option>)}
            </Select>
            <Input aria-label={`Rule ${i + 1} minimum amount`} type="number" min="0" placeholder="From amount" value={r.minAmount} onChange={(e) => update(i, { minAmount: Number(e.target.value) })} />
            <Select aria-label={`Rule ${i + 1} approver`} value={r.roleId ? `r:${r.roleId}` : r.userId ? `u:${r.userId}` : ''}
              onChange={(e) => update(i, { roleId: e.target.value.startsWith('r:') ? e.target.value.slice(2) : null, userId: e.target.value.startsWith('u:') ? e.target.value.slice(2) : null })}>
              <option value="">Anyone with the approve permission</option>
              <optgroup label="Role">{roleList.map((x) => <option key={x.id} value={`r:${x.id}`}>{x.name}</option>)}</optgroup>
              <optgroup label="User">{users.map((u) => <option key={u.id} value={`u:${u.id}`}>{u.displayName}</option>)}</optgroup>
            </Select>
            <Button variant="ghost" aria-label={`Remove rule ${i + 1}`} onClick={() => setRows(rows.filter((_, j) => j !== i))}>✕</Button>
          </div>
        ))}
        {rows.length < 50 && (
          <Button variant="secondary" onClick={() => setRows([...rows, { level: Math.min(5, Math.max(0, ...rows.map((r) => r.level)) + 1), name: '', minAmount: 0, roleId: null, userId: null, department: null, projectId: null }])}>
            Add rule
          </Button>
        )}
      </div>
    </Card>
  )
}
