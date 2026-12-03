import { useQuery } from '@tanstack/react-query'
import { useDeferredValue, useState, type FormEvent } from 'react'
import { api, json } from '../../lib/api'
import type { Company, Paged } from '../../lib/types'
import { useSave } from '../../lib/useSave'
import { useAccess } from '../../lib/access'
import { DataTable, Pager } from '../../components/DataTable'
import { Alert, Button, Card, Field, Input, Modal, StatusBadge, fieldErrors } from '../../components/ui'

type User = {
  id: string; email: string; displayName: string; status: 1 | 2; isTenantAdmin: boolean; allCompanies: boolean
  roleIds: string[]; roleNames: string[]; companyIds: string[]; lastLoginAt: string | null; isLocked: boolean; rowVersion: number; mfaEnabled?: boolean
}
type Role = { id: string; name: string }

export function UsersPage() {
  const { can } = useAccess()
  const [search, setSearch] = useState('')
  const [page, setPage] = useState(1)
  const [editing, setEditing] = useState<User | 'new' | null>(null)
  const term = useDeferredValue(search)
  const users = useQuery({ queryKey: ['users', term, page], queryFn: () => api<Paged<User>>(`/users?search=${encodeURIComponent(term)}&page=${page}`) })

  return (
    <div className="space-y-6">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <h1 className="text-2xl font-semibold text-slate-900">Users</h1>
        {can('setup.users.manage') && <Button onClick={() => setEditing('new')}>New user</Button>}
      </div>
      <Card title={`${users.data?.total ?? ''} users`} actions={<Input placeholder="Search name or email" value={search} onChange={(e) => { setSearch(e.target.value); setPage(1) }} className="w-48 sm:w-64" />}>
        <DataTable
          rows={users.data?.items}
          loading={users.isLoading}
          onRowClick={can('setup.users.manage') ? setEditing : undefined}
          columns={[
            { header: 'Name', cell: (u) => <span className="font-medium">{u.displayName}</span> },
            { header: 'Email', cell: (u) => u.email },
            { header: 'Roles', cell: (u) => (u.isTenantAdmin ? 'Tenant admin' : u.roleNames.join(', ') || '–') },
            { header: 'Two-step', cell: (u) => (u.mfaEnabled ? <span className="text-xs font-medium text-green-700">On</span> : <span className="text-xs text-slate-400">Off</span>), className: 'hidden lg:table-cell' },
            { header: 'Last sign-in', cell: (u) => (u.lastLoginAt ? new Date(u.lastLoginAt).toLocaleString() : 'Never'), className: 'hidden md:table-cell' },
            { header: 'Status', cell: (u) => (u.isLocked ? <span className="text-xs font-medium text-amber-700">Locked</span> : <StatusBadge active={u.status === 1} />) },
          ]}
        />
        {users.data && <Pager page={page} pageSize={users.data.pageSize} total={users.data.total} onPage={setPage} />}
      </Card>
      {editing && <UserEditor user={editing === 'new' ? null : editing} onClose={() => setEditing(null)} />}
    </div>
  )
}

function UserEditor({ user, onClose }: { user: User | null; onClose: () => void }) {
  const roles = useQuery({ queryKey: ['roles'], queryFn: () => api<Role[]>('/roles') })
  const companies = useQuery({ queryKey: ['companies', 'all'], queryFn: () => api<Paged<Company>>('/companies?pageSize=200') })
  const [form, setForm] = useState({
    email: user?.email ?? '', displayName: user?.displayName ?? '', password: '', active: user ? user.status === 1 : true,
    isTenantAdmin: user?.isTenantAdmin ?? false, allCompanies: user?.allCompanies ?? true,
    roleIds: user?.roleIds ?? [], companyIds: user?.companyIds ?? [],
  })
  const [newPassword, setNewPassword] = useState('')
  const save = useSave(
    () => user
      ? api(`/users/${user.id}`, json({ ...form, status: form.active ? 1 : 2, rowVersion: user.rowVersion }, 'PUT'))
      : api('/users', json(form)),
    [['users']], onClose)
  const reset = useSave(() => api(`/users/${user!.id}/password`, json({ newPassword })), [['users']], () => setNewPassword(''))
  const resetMfa = useSave(() => api(`/users/${user!.id}/mfa/reset`, { method: 'POST' }), [['users']])

  const toggle = (key: 'roleIds' | 'companyIds', id: string) =>
    setForm({ ...form, [key]: form[key].includes(id) ? form[key].filter((x) => x !== id) : [...form[key], id] })
  const err = (f: string) => fieldErrors(save.problem?.errors, f)

  function submit(e: FormEvent) {
    e.preventDefault()
    save.mutate(undefined)
  }

  return (
    <Modal title={user ? `Edit ${user.displayName}` : 'New user'} open onClose={onClose}>
      <form onSubmit={submit} className="space-y-4">
        {save.problem && !save.problem.errors && <Alert>{save.problem.title}</Alert>}
        <div className="grid gap-4 sm:grid-cols-2">
          <Field label="Email" error={err('email')}><Input type="email" value={form.email} disabled={!!user} onChange={(e) => setForm({ ...form, email: e.target.value })} required /></Field>
          <Field label="Display name" error={err('displayName')}><Input value={form.displayName} onChange={(e) => setForm({ ...form, displayName: e.target.value })} required /></Field>
          {!user && <Field label="Initial password" error={err('password')} hint="At least 10 characters with letters and digits"><Input type="password" value={form.password} onChange={(e) => setForm({ ...form, password: e.target.value })} required /></Field>}
        </div>
        <div className="flex flex-wrap gap-6 text-sm">
          <label className="flex items-center gap-2"><input type="checkbox" checked={form.isTenantAdmin} onChange={(e) => setForm({ ...form, isTenantAdmin: e.target.checked })} /> Tenant admin (all permissions)</label>
          {user && <label className="flex items-center gap-2"><input type="checkbox" checked={form.active} onChange={(e) => setForm({ ...form, active: e.target.checked })} /> Active</label>}
        </div>
        {err('isTenantAdmin') && <Alert>{err('isTenantAdmin')!.join(' ')}</Alert>}
        <fieldset disabled={form.isTenantAdmin} className="disabled:opacity-50">
          <legend className="mb-2 text-sm font-medium text-slate-700">Roles</legend>
          <div className="grid gap-2 sm:grid-cols-2">
            {roles.data?.map((r) => (
              <label key={r.id} className="flex items-center gap-2 text-sm"><input type="checkbox" checked={form.roleIds.includes(r.id)} onChange={() => toggle('roleIds', r.id)} /> {r.name}</label>
            ))}
          </div>
        </fieldset>
        <fieldset>
          <legend className="mb-2 text-sm font-medium text-slate-700">Company access</legend>
          <label className="mb-2 flex items-center gap-2 text-sm"><input type="checkbox" checked={form.allCompanies} onChange={(e) => setForm({ ...form, allCompanies: e.target.checked })} /> All companies</label>
          {!form.allCompanies && (
            <div className="grid gap-2 sm:grid-cols-2">
              {companies.data?.items.map((c) => (
                <label key={c.id} className="flex items-center gap-2 text-sm"><input type="checkbox" checked={form.companyIds.includes(c.id)} onChange={() => toggle('companyIds', c.id)} /> {c.code} · {c.legalName}</label>
              ))}
            </div>
          )}
          {err('companyIds') && <p className="mt-1 text-xs text-red-600">{err('companyIds')!.join(' ')}</p>}
        </fieldset>
        <div className="flex justify-end"><Button type="submit" disabled={save.isPending}>Save user</Button></div>
      </form>
      {user && (
        <form onSubmit={(e) => { e.preventDefault(); reset.mutate(undefined) }} className="mt-6 flex items-end gap-2 border-t border-slate-200 pt-4">
          <Field label="Set a new password" error={fieldErrors(reset.problem?.errors, 'newPassword')} className="flex-1">
            <Input type="password" value={newPassword} onChange={(e) => setNewPassword(e.target.value)} required />
          </Field>
          <Button type="submit" variant="secondary" disabled={reset.isPending}>{reset.isSuccess ? 'Password set' : 'Set password'}</Button>
        </form>
      )}
      {user?.mfaEnabled && (
        <div className="mt-4 flex items-center justify-between gap-3 border-t border-slate-200 pt-4 text-sm">
          <span className="text-slate-600">Two-step sign-in is on. Lost phone and recovery codes? Switch it off so they can sign in with the password and set it up again.</span>
          <Button variant="secondary" disabled={resetMfa.isPending || resetMfa.isSuccess} onClick={() => resetMfa.mutate(undefined)}>{resetMfa.isSuccess ? 'Switched off' : 'Switch off'}</Button>
        </div>
      )}
    </Modal>
  )
}
