import { useQuery } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { api, json } from '../../lib/api'
import { useSave } from '../../lib/useSave'
import { useAccess } from '../../lib/access'
import { DataTable } from '../../components/DataTable'
import { Alert, Button, Card, Field, Input, Modal, fieldErrors } from '../../components/ui'

type Role = { id: string; name: string; description: string | null; permissions: string[]; isSystem: boolean; userCount: number; rowVersion: number }
type Permission = { code: string; group: string; description: string }

export function RolesPage() {
  const { can } = useAccess()
  const roles = useQuery({ queryKey: ['roles'], queryFn: () => api<Role[]>('/roles') })
  const [editing, setEditing] = useState<Role | 'new' | null>(null)

  return (
    <div className="space-y-6">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <h1 className="text-2xl font-semibold text-slate-900">Roles</h1>
        {can('setup.users.manage') && <Button onClick={() => setEditing('new')}>New role</Button>}
      </div>
      <Card>
        <DataTable
          rows={roles.data}
          loading={roles.isLoading}
          onRowClick={can('setup.users.manage') ? setEditing : undefined}
          columns={[
            { header: 'Role', cell: (r) => <span className="font-medium">{r.name}</span> },
            { header: 'Description', cell: (r) => r.description ?? '–', className: 'hidden md:table-cell' },
            { header: 'Permissions', cell: (r) => r.permissions.length, className: 'text-right' },
            { header: 'Users', cell: (r) => r.userCount, className: 'text-right' },
          ]}
        />
      </Card>
      {editing && <RoleEditor role={editing === 'new' ? null : editing} onClose={() => setEditing(null)} />}
    </div>
  )
}

function RoleEditor({ role, onClose }: { role: Role | null; onClose: () => void }) {
  const catalog = useQuery({ queryKey: ['permissions'], queryFn: () => api<Permission[]>('/permissions'), staleTime: Infinity })
  const [form, setForm] = useState({ name: role?.name ?? '', description: role?.description ?? '', permissions: role?.permissions ?? [] })
  const save = useSave(() => role ? api(`/roles/${role.id}`, json({ ...form, rowVersion: role.rowVersion }, 'PUT')) : api('/roles', json(form)), [['roles']], onClose)
  const remove = useSave(() => api(`/roles/${role!.id}`, { method: 'DELETE' }), [['roles']], onClose)
  const groups = Object.entries(Object.groupBy(catalog.data ?? [], (p) => p.group))

  const toggle = (code: string) =>
    setForm({ ...form, permissions: form.permissions.includes(code) ? form.permissions.filter((p) => p !== code) : [...form.permissions, code] })

  function submit(e: FormEvent) {
    e.preventDefault()
    save.mutate(undefined)
  }

  return (
    <Modal title={role ? `Edit ${role.name}` : 'New role'} open onClose={onClose}>
      <form onSubmit={submit} className="space-y-4">
        {(save.problem?.title && !save.problem.errors) && <Alert>{save.problem.title}</Alert>}
        {remove.problem && <Alert>{remove.problem.title}</Alert>}
        <div className="grid gap-4 sm:grid-cols-2">
          <Field label="Name" error={fieldErrors(save.problem?.errors, 'name')}><Input value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} required /></Field>
          <Field label="Description"><Input value={form.description} onChange={(e) => setForm({ ...form, description: e.target.value })} /></Field>
        </div>
        <div className="space-y-4">
          {groups.map(([group, permissions]) => (
            <fieldset key={group}>
              <legend className="mb-1.5 text-xs font-semibold tracking-wide text-slate-500 uppercase">{group}</legend>
              <div className="grid gap-1.5 sm:grid-cols-2">
                {permissions!.map((p) => (
                  <label key={p.code} className="flex items-start gap-2 text-sm">
                    <input type="checkbox" className="mt-0.5" checked={form.permissions.includes(p.code)} onChange={() => toggle(p.code)} /> {p.description}
                  </label>
                ))}
              </div>
            </fieldset>
          ))}
        </div>
        <div className="flex justify-between">
          {role && !role.isSystem ? <Button type="button" variant="secondary" onClick={() => remove.mutate(undefined)}>Delete role</Button> : <span />}
          <Button type="submit" disabled={save.isPending}>Save role</Button>
        </div>
      </form>
    </Modal>
  )
}
