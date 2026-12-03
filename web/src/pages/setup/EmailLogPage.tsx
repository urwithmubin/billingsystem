import { useQuery } from '@tanstack/react-query'
import { useDeferredValue, useState } from 'react'
import { api } from '../../lib/api'
import type { Paged } from '../../lib/types'
import { DataTable, Pager } from '../../components/DataTable'
import { DocumentStatus } from '../../components/DocumentStatus'
import { Card, Input, Select } from '../../components/ui'

type Email = { id: string; to: string; subject: string; body: string; category: string | null; status: number; attempts: number; createdAt: string; sentAt: string | null; lastError: string | null; attachmentName?: string | null }

const statuses: Record<number, { label: string; tone: string }> = {
  1: { label: 'Queued', tone: 'bg-amber-50 text-amber-800 ring-amber-200' },
  2: { label: 'Sent', tone: 'bg-green-50 text-green-700 ring-green-200' },
  3: { label: 'Failed', tone: 'bg-red-50 text-red-700 ring-red-200' },
}

/** What the platform e-mailed on this tenant's behalf (approval requests and outcomes). */
export function EmailLogPage() {
  const [page, setPage] = useState(1)
  const [status, setStatus] = useState('')
  const [search, setSearch] = useState('')
  const term = useDeferredValue(search)
  const [open, setOpen] = useState<string | null>(null)
  const query = new URLSearchParams({ search: term, page: String(page), pageSize: '50' })
  if (status) query.set('status', status)
  const rows = useQuery({ queryKey: ['/email-outbox', query.toString()], queryFn: () => api<Paged<Email>>(`/email-outbox?${query}`), refetchInterval: 15_000 })

  return (
    <div className="space-y-6">
      <div>
        <h1 className="text-2xl font-semibold text-slate-900">E-mail log</h1>
        <p className="mt-1 text-sm text-slate-500">Everything the platform e-mails: approvals and their outcomes, password resets, recurring invoice drafts and scheduled reports. Failed sends are retried up to five times.</p>
      </div>
      <Card
        title={rows.data ? `${rows.data.total} e-mails` : ''}
        actions={
          <div className="flex gap-2">
            <Select aria-label="Status" className="w-32" value={status} onChange={(e) => { setStatus(e.target.value); setPage(1) }}>
              <option value="">All</option>
              {Object.entries(statuses).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}
            </Select>
            <Input placeholder="Recipient or subject" className="w-48" value={search} onChange={(e) => { setSearch(e.target.value); setPage(1) }} />
          </div>
        }
      >
        <DataTable
          rows={rows.data?.items}
          loading={rows.isLoading}
          empty="Nothing sent yet."
          onRowClick={(m) => setOpen(open === m.id ? null : m.id)}
          columns={[
            { header: 'Queued', cell: (m) => new Date(m.createdAt).toLocaleString(), className: 'whitespace-nowrap' },
            { header: 'To', cell: (m) => m.to },
            {
              header: 'Subject',
              cell: (m) => (
                <div>
                  {m.subject}
                  {m.attachmentName && <span className="ml-2 text-xs text-slate-500">📎 {m.attachmentName}</span>}
                  {open === m.id && <pre className="mt-2 whitespace-pre-wrap rounded bg-slate-50 p-3 font-sans text-xs text-slate-700">{m.body}</pre>}
                  {open === m.id && m.lastError && <p className="mt-1 text-xs text-red-700">Last error: {m.lastError}</p>}
                </div>
              ),
            },
            { header: 'Status', cell: (m) => <span className="flex items-center gap-2"><DocumentStatus status={m.status} labels={statuses} />{m.attempts > 1 && <span className="text-xs text-slate-500">{m.attempts} tries</span>}</span> },
          ]}
        />
        {rows.data && <Pager page={page} pageSize={rows.data.pageSize} total={rows.data.total} onPage={setPage} />}
      </Card>
    </div>
  )
}
