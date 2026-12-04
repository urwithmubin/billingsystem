import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { api, json } from '../../lib/api'
import type { Paged } from '../../lib/types'
import { useSave } from '../../lib/useSave'
import { Alert, Button, Card, Input, Select } from '../../components/ui'

type Level = { level: number; name: string; minAmount: number; roleId: string | null; userId: string | null }
const kinds = [['Invoice', 'Invoices'], ['Expense', 'Expenses'], ['TravelRequest', 'Travel requests'], ['Advance', 'Advances'], ['Reimbursement', 'Reimbursements']] as const

export function ApprovalLevelsPage() {
  const [kind, setKind] = useState<string>('Invoice')
  const levels = useQuery({ queryKey: ['approval-levels', kind], queryFn: () => api<Level[]>(`/approval-levels/${kind}`) })
  return (
    <div className="space-y-6">
      <h1 className="text-2xl font-semibold text-slate-900">Approval levels</h1>
      <p className="max-w-3xl text-sm text-slate-600">
        Each document goes through every level whose minimum amount it reaches, in order. Pick who approves at each level by role or by user.
        With no levels set, one approval by anyone holding the approve permission is needed. People cannot approve what they submitted (tenant admins excepted).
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
  const roleList = Array.isArray(roles) ? roles : roles?.items ?? []
  const save = useSave(() => api(`/approval-levels/${kind}`, json(rows, 'PUT')), [['approval-levels', kind]])
  const update = (i: number, patch: Partial<Level>) => setRows(rows.map((r, j) => (j === i ? { ...r, ...patch } : r)))

  return (
    <Card title="Levels" actions={<Button disabled={save.isPending} onClick={() => save.mutate(undefined)}>Save levels</Button>}>
      {save.problem && <div className="mb-3"><Alert>{save.problem.errors ? Object.values(save.problem.errors).flat().join(' ') : save.problem.title}</Alert></div>}
      {save.isSuccess && <p className="mb-3 text-sm text-green-700">Saved.</p>}
      <div className="space-y-2">
        {rows.length === 0 && <p className="text-sm text-slate-500">No levels: one approval by a holder of the approve permission.</p>}
        {rows.map((r, i) => (
          <div key={i} className="grid gap-2 sm:grid-cols-[60px_1fr_150px_1fr_auto]">
            <Input aria-label={`Level ${i + 1} number`} type="number" min="1" max="5" value={r.level} onChange={(e) => update(i, { level: Number(e.target.value) })} />
            <Input aria-label={`Level ${i + 1} name`} placeholder="Name, e.g. Finance head" value={r.name} onChange={(e) => update(i, { name: e.target.value })} />
            <Input aria-label={`Level ${i + 1} minimum amount`} type="number" min="0" placeholder="From amount" value={r.minAmount} onChange={(e) => update(i, { minAmount: Number(e.target.value) })} />
            <Select aria-label={`Level ${i + 1} approver`} value={r.roleId ? `r:${r.roleId}` : r.userId ? `u:${r.userId}` : ''}
              onChange={(e) => update(i, { roleId: e.target.value.startsWith('r:') ? e.target.value.slice(2) : null, userId: e.target.value.startsWith('u:') ? e.target.value.slice(2) : null })}>
              <option value="">Anyone with the approve permission</option>
              <optgroup label="Role">{roleList.map((x) => <option key={x.id} value={`r:${x.id}`}>{x.name}</option>)}</optgroup>
              <optgroup label="User">{users.map((u) => <option key={u.id} value={`u:${u.id}`}>{u.displayName}</option>)}</optgroup>
            </Select>
            <Button variant="ghost" aria-label={`Remove level ${i + 1}`} onClick={() => setRows(rows.filter((_, j) => j !== i))}>✕</Button>
          </div>
        ))}
        {rows.length < 5 && <Button variant="secondary" onClick={() => setRows([...rows, { level: rows.length + 1, name: '', minAmount: 0, roleId: null, userId: null }])}>Add level</Button>}
      </div>
    </Card>
  )
}
