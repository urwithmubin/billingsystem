import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useRef, useState } from 'react'
import { ApiError, api, apiBlob } from '../lib/api'
import { Alert, Button, Card } from './ui'

type Attachment = { id: string; fileName: string; contentType: string; sizeBytes: number; uploadedAt: string }

const size = (n: number) => (n > 1024 * 1024 ? `${(n / 1024 / 1024).toFixed(1)} MB` : `${Math.max(1, Math.round(n / 1024))} KB`)

/** Files attached to a record: list, download, upload and remove (PDF, images, Office, CSV; 10 MB each). */
export function Attachments({ entityType, entityId, canEdit }: { entityType: string; entityId: string; canEdit: boolean }) {
  const queryClient = useQueryClient()
  const input = useRef<HTMLInputElement>(null)
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  const key = ['attachments', entityType, entityId]
  const list = useQuery({ queryKey: key, queryFn: () => api<Attachment[]>(`/attachments?entityType=${entityType}&entityId=${entityId}`) })

  async function run(work: () => Promise<unknown>) {
    setError(null)
    setBusy(true)
    try {
      await work()
      await queryClient.invalidateQueries({ queryKey: key })
    } catch (e) {
      setError(e instanceof ApiError ? Object.values(e.problem.errors ?? {}).flat().join(' ') || e.problem.title || 'Something went wrong.' : 'Something went wrong.')
    } finally {
      setBusy(false)
    }
  }

  async function upload(file: File) {
    const form = new FormData()
    form.set('entityType', entityType)
    form.set('entityId', entityId)
    form.set('file', file)
    await run(() => api('/attachments', { method: 'POST', body: form }))
    if (input.current) input.current.value = ''
  }

  async function open(a: Attachment) {
    const blob = await apiBlob(`/attachments/${a.id}/content`)
    const url = URL.createObjectURL(blob)
    const link = document.createElement('a')
    link.href = url
    link.download = a.fileName
    link.click()
    setTimeout(() => URL.revokeObjectURL(url), 10_000)
  }

  return (
    <Card
      title="Attachments"
      actions={canEdit && (
        <>
          <input ref={input} type="file" className="hidden" aria-label="Attach file" accept=".pdf,.png,.jpg,.jpeg,.xlsx,.docx,.csv,.txt"
            onChange={(e) => e.target.files?.[0] && upload(e.target.files[0])} />
          <Button type="button" variant="secondary" disabled={busy} onClick={() => input.current?.click()}>Attach file</Button>
        </>
      )}
    >
      {error && <div className="mb-3"><Alert>{error}</Alert></div>}
      {list.data?.length ? (
        <ul className="divide-y divide-slate-100 text-sm">
          {list.data.map((a) => (
            <li key={a.id} className="flex items-center justify-between gap-3 py-2">
              <button type="button" className="truncate text-left text-brand-700 hover:underline" onClick={() => open(a)}>{a.fileName}</button>
              <span className="flex shrink-0 items-center gap-3 text-slate-500">
                {size(a.sizeBytes)}
                {canEdit && <Button type="button" variant="ghost" aria-label={`Remove ${a.fileName}`} disabled={busy} onClick={() => run(() => api(`/attachments/${a.id}`, { method: 'DELETE' }))}>✕</Button>}
              </span>
            </li>
          ))}
        </ul>
      ) : (
        <p className="text-sm text-slate-500">{list.isLoading ? 'Loading…' : 'No files attached.'}</p>
      )}
    </Card>
  )
}
