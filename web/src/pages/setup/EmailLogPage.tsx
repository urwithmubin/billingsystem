import { useQuery } from '@tanstack/react-query'
import { useDeferredValue, useState } from 'react'
import { api } from '../../lib/api'
import { count } from '../../lib/format'
import type { Paged } from '../../lib/types'
import { DataTable, Pager } from '../../components/DataTable'
import { DocumentStatus } from '../../components/DocumentStatus'
import { ListCard, PageHeader, SearchInput, StatusTabs, type Tone } from '../../components/ui'

type Email = { id: string; to: string; subject: string; body: string; category: string | null; status: number; attempts: number; createdAt: string; sentAt: string | null; lastError: string | null; attachmentName?: string | null }

const statuses: Record<number, { label: string; tone: Tone }> = {
  1: { label: 'Queued', tone: 'warn' },
  2: { label: 'Sent', tone: 'good' },
  3: { label: 'Failed', tone: 'bad' },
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
      <PageHeader title="E-mail log" subtitle="Everything the platform e-mails: approvals and their outcomes, password resets, recurring invoice drafts and scheduled reports. Failed sends are retried up to five times." />
      <ListCard
        tabs={<StatusTabs labels={statuses} value={status} onChange={(v) => { setStatus(v); setPage(1) }} />}
        search={<SearchInput placeholder="Recipient or subject" value={search} onChange={(e) => { setSearch(e.target.value); setPage(1) }} />}
        count={rows.data && count(rows.data.total, 'e-mail')}
      >
        <DataTable
          rows={rows.data?.items}
          loading={rows.isLoading} error={rows.isError}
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
                  {m.attachmentName && <span className="ml-2 text-xs text-muted">Attachment: {m.attachmentName}</span>}
                  {open === m.id && <pre className="mt-2 whitespace-pre-wrap rounded bg-sunken p-3 font-sans text-xs text-ink-2">{m.body}</pre>}
                  {open === m.id && m.lastError && <p className="mt-1 text-xs text-bad">Last error: {m.lastError}</p>}
                </div>
              ),
            },
            { header: 'Status', cell: (m) => <span className="flex items-center gap-2"><DocumentStatus status={m.status} labels={statuses} />{m.attempts > 1 && <span className="text-xs text-muted">{m.attempts} tries</span>}</span> },
          ]}
        />
        {rows.data && <Pager page={page} pageSize={rows.data.pageSize} total={rows.data.total} onPage={setPage} />}
      </ListCard>
    </div>
  )
}
