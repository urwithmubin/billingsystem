import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { api, json } from '../../lib/api'
import type { Paged } from '../../lib/types'
import { useSave } from '../../lib/useSave'
import { useList } from '../../lib/options'
import { Alert, Button, Card, IconButton, Input, Notice, PageHeader, Select, Tabs } from '../../components/ui'

type Level = {
  level: number; name: string; minAmount: number; roleId: string | null; userId: string | null; department: string | null; projectId: string | null
  escalateAfterHours: number | null; escalateToUserId: string | null; escalateToRoleId: string | null
}
const kinds = [['Invoice', 'Invoices'], ['Expense', 'Expenses'], ['TravelRequest', 'Travel requests'], ['Advance', 'Advances'], ['Reimbursement', 'Reimbursements']] as const

export function ApprovalLevelsPage() {
  const [kind, setKind] = useState<string>('Invoice')
  const levels = useQuery({ queryKey: ['approval-levels', kind], queryFn: () => api<Level[]>(`/approval-levels/${kind}`) })
  return (
    <div className="space-y-6">
      <PageHeader title="Approval levels" subtitle="Each document goes through every level whose minimum amount it reaches, in order. Pick who approves at each level by role or by user." />
      <details className="max-w-3xl text-sm text-ink-2">
        <summary className="link w-fit">How rules are applied</summary>
        <ul className="mt-3 list-disc space-y-2 pl-5">
          <li>A rule can be limited to one department or project. At each level the most specific matching rule is used (project, then department, then the general rule), so keep a general rule as the fallback.</li>
          <li>Expenses and claims use the employee's department; invoices use their project's department.</li>
          <li>With no rules set, or none that match, one approval by anyone holding the approve permission is needed. People cannot approve what they submitted (tenant admins excepted).</li>
          <li>If a rule has an escalation, a document still waiting after that many hours is escalated: the chosen user or role can approve it too and is e-mailed (with nobody chosen, the approvers get a reminder).</li>
          <li>Approvers who are away can hand over their approvals from My account.</li>
        </ul>
      </details>
      <Tabs label="Document type" items={kinds} value={kind} onChange={setKind} />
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
      {save.isSuccess && <div className="mb-3"><Notice tone="good">Rules saved.</Notice></div>}
      <datalist id="departments">{departments.map((d) => <option key={d} value={d} />)}</datalist>
      <div className="space-y-2">
        {rows.length === 0 && <p className="text-sm text-muted">No rules: one approval by a holder of the approve permission.</p>}
        {rows.length > 0 && (
          <div className="hidden gap-2 text-xs font-medium text-muted lg:grid lg:grid-cols-[60px_1fr_150px_170px_130px_1fr_auto]">
            <span>Level</span><span>Name</span><span>Department</span><span>Project</span><span>From amount</span><span>Approver</span><span />
          </div>
        )}
        {rows.map((r, i) => (
          <div key={i} className="space-y-2 border-b border-rule pb-3">
          <div className="grid gap-2 sm:grid-cols-2 lg:grid-cols-[60px_1fr_150px_170px_130px_1fr_auto]">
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
            <IconButton icon="trash" label={`Remove rule ${i + 1}`} onClick={() => setRows(rows.filter((_, j) => j !== i))} />
          </div>
          <div className="flex flex-wrap items-center gap-2 text-sm text-ink-2 lg:pl-[68px]">
            <span>Escalate if still waiting after</span>
            <Input aria-label={`Rule ${i + 1} escalate after hours`} className="w-24" type="number" min="1" max="720" placeholder="hours"
              value={r.escalateAfterHours ?? ''} onChange={(e) => update(i, { escalateAfterHours: e.target.value ? Number(e.target.value) : null })} />
            <span>hours to</span>
            <Select aria-label={`Rule ${i + 1} escalate to`} className="w-64" value={r.escalateToRoleId ? `r:${r.escalateToRoleId}` : r.escalateToUserId ? `u:${r.escalateToUserId}` : ''}
              onChange={(e) => update(i, { escalateToRoleId: e.target.value.startsWith('r:') ? e.target.value.slice(2) : null, escalateToUserId: e.target.value.startsWith('u:') ? e.target.value.slice(2) : null })}>
              <option value="">Nobody (remind the approvers)</option>
              <optgroup label="Role">{roleList.map((x) => <option key={x.id} value={`r:${x.id}`}>{x.name}</option>)}</optgroup>
              <optgroup label="User">{users.map((u) => <option key={u.id} value={`u:${u.id}`}>{u.displayName}</option>)}</optgroup>
            </Select>
          </div>
          </div>
        ))}
        {rows.length < 50 && (
          <Button variant="secondary" onClick={() => setRows([...rows, { level: Math.min(5, Math.max(0, ...rows.map((r) => r.level)) + 1), name: '', minAmount: 0, roleId: null, userId: null, department: null, projectId: null, escalateAfterHours: null, escalateToUserId: null, escalateToRoleId: null }])}>
            Add rule
          </Button>
        )}
      </div>
    </Card>
  )
}
