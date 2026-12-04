import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { useLocation, useNavigate } from 'react-router-dom'
import { api, json } from '../lib/api'
import { useAccess } from '../lib/access'
import { useSave } from '../lib/useSave'
import { Alert, Button, Field, Input, Modal, Select, fieldErrors } from './ui'

type SavedView = { id: string; page: string; name: string; query: string; shared: boolean; ownerName: string; mine: boolean }

const normalize = (search: string) => {
  const params = new URLSearchParams(search)
  params.sort()
  return params.toString()
}

/**
 * Saved filters for a dashboard or report. A view is the page's query string, so applying one is just navigating to it.
 * `page` defaults to the current path.
 */
export function SavedViews({ page }: { page?: string }) {
  const location = useLocation()
  const navigate = useNavigate()
  const { can } = useAccess()
  const key = page ?? location.pathname.replace(/^\//, '')
  const queryKey = ['saved-views', key]
  const views = useQuery({ queryKey, queryFn: () => api<SavedView[]>(`/saved-views?page=${encodeURIComponent(key)}`) })
  const [open, setOpen] = useState(false)
  const [name, setName] = useState('')
  const [shared, setShared] = useState(false)
  const current = views.data?.find((v) => normalize(v.query) === normalize(location.search))
  const save = useSave(() => api<SavedView>('/saved-views', json({ page: key, name, query: location.search, shared })), [queryKey], () => setOpen(false))
  const remove = useSave((id: string) => api<void>(`/saved-views/${id}`, { method: 'DELETE' }), [queryKey])

  return (
    <>
      {!!views.data?.length && (
        <Select aria-label="Saved views" className="w-auto" value={current?.id ?? ''}
          onChange={(e) => {
            const v = views.data?.find((x) => x.id === e.target.value)
            if (v) navigate({ search: v.query ? `?${v.query}` : '' })
          }}>
          <option value="">Saved views…</option>
          {views.data.map((v) => <option key={v.id} value={v.id}>{v.name}{v.mine ? '' : ` · ${v.ownerName}`}</option>)}
        </Select>
      )}
      <Button variant="secondary" onClick={() => { save.setProblem(null); setName(current?.mine ? current.name : ''); setShared(current?.mine ? current.shared : false); setOpen(true) }}>
        Save view
      </Button>
      {current?.mine && <Button variant="ghost" disabled={remove.isPending} onClick={() => remove.mutate(current.id)} title={`Delete “${current.name}”`}>Delete view</Button>}

      <Modal title="Save this view" open={open} onClose={() => setOpen(false)}>
        <div className="space-y-4">
          <p className="text-sm text-slate-600">Saves the filters you have set on this page so you can come back to them in one click.</p>
          <Field label="Name" hint="Saving under one of your existing names replaces it." error={fieldErrors(save.problem?.errors, 'name')}>
            <Input autoFocus maxLength={80} value={name} onChange={(e) => setName(e.target.value)} />
          </Field>
          {can('reports.view') && (
            <label className="flex items-center gap-2 text-sm">
              <input type="checkbox" checked={shared} onChange={(e) => setShared(e.target.checked)} />
              Share with everyone in the organization
            </label>
          )}
          {save.problem && !save.problem.errors && <Alert>{save.problem.title}</Alert>}
          <div className="flex justify-end"><Button disabled={!name.trim() || save.isPending} onClick={() => save.mutate(undefined)}>Save view</Button></div>
        </div>
      </Modal>
    </>
  )
}
