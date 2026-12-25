import { useQuery } from '@tanstack/react-query'
import { useDeferredValue, useState } from 'react'
import { api } from '../../lib/api'
import { useAccess } from '../../lib/access'
import { count } from '../../lib/format'
import type { Paged } from '../../lib/types'
import { useSave } from '../../lib/useSave'
import { DataTable, Pager } from '../../components/DataTable'
import { DocumentStatus } from '../../components/DocumentStatus'
import { useUrlFilters } from '../../components/ListFilters'
import { Alert, Button, ListCard, Modal, PageHeader, SearchInput, Select, StatusTabs, type Tone } from '../../components/ui'

type Message = {
  id: string; channel: number; to: string; subject: string; body: string | null; category: string | null; status: number; attempts: number
  createdAt: string; sentAt: string | null; lastError: string | null; attachmentName: string | null; sentFrom: string | null
  triggeredBy: string | null; providerMessageId: string | null; canResend: boolean
}

const statuses: Record<number, { label: string; tone: Tone }> = {
  1: { label: 'Queued', tone: 'warn' },
  2: { label: 'Sent', tone: 'good' },
  3: { label: 'Failed', tone: 'bad' },
  4: { label: 'Not sent', tone: 'neutral' },
}
const channels: Record<number, string> = { 1: 'E-mail', 2: 'WhatsApp' }
const time = (v: string | null) => (v ? new Date(v).toLocaleString('en-IN', { dateStyle: 'medium', timeStyle: 'short' }) : '–')
const recipient = (m: Message) => (m.channel === 2 ? `+${m.to}` : m.to)

/** Every e-mail and WhatsApp message sent for this tenant: to whom, from which account, and why it failed when it did. */
export function MessageLogPage() {
  const [page, setPage] = useState(1)
  const { get, set } = useUrlFilters(() => setPage(1))
  const status = get('status')
  const channel = get('channel')
  const search = get('search')
  const term = useDeferredValue(search)
  const [openId, setOpenId] = useState<string | null>(null)
  const query = new URLSearchParams({ search: term, page: String(page), pageSize: '50' })
  if (status) query.set('status', status)
  if (channel) query.set('channel', channel)
  const rows = useQuery({ queryKey: ['/email-outbox', query.toString()], queryFn: () => api<Paged<Message>>(`/email-outbox?${query}`), refetchInterval: 15_000 })
  const open = rows.data?.items.find((m) => m.id === openId)

  return (
    <div className="space-y-6">
      <PageHeader title="Message log" subtitle="Every e-mail and WhatsApp message the system sends for you, with the account it left from and the reason when it could not be sent. Temporary failures are tried up to five times." />
      <ListCard
        tabs={<StatusTabs labels={statuses} value={status} onChange={(v) => set('status', v)} />}
        search={<SearchInput placeholder="Recipient or subject" value={search} onChange={(e) => set('search', e.target.value)} />}
        filters={(
          <Select aria-label="Channel" className="w-auto" value={channel} onChange={(e) => set('channel', e.target.value)}>
            <option value="">All channels</option>
            <option value="1">E-mail</option>
            <option value="2">WhatsApp</option>
          </Select>
        )}
        count={rows.data && count(rows.data.total, 'message')}
      >
        <DataTable
          rows={rows.data?.items}
          loading={rows.isLoading} error={rows.isError}
          empty={status || channel || search ? 'No messages match these filters.' : 'Nothing sent yet. Approval requests, reports and invoices you send appear here.'}
          onRowClick={(m) => setOpenId(m.id)}
          columns={[
            { header: 'Created', cell: (m) => time(m.createdAt), className: 'whitespace-nowrap' },
            { header: 'Channel', cell: (m) => channels[m.channel] },
            { header: 'To', cell: recipient, className: 'whitespace-nowrap' },
            { header: 'Subject', cell: (m) => <div className="min-w-56">{m.subject}{m.lastError && m.status !== 2 && <p className="mt-0.5 text-xs text-muted">{m.lastError}</p>}</div> },
            { header: 'Started by', cell: (m) => m.triggeredBy ?? 'System', className: 'whitespace-nowrap' },
            { header: 'Status', cell: (m) => <DocumentStatus status={m.status} labels={statuses} /> },
          ]}
        />
        {rows.data && <Pager page={page} pageSize={rows.data.pageSize} total={rows.data.total} onPage={setPage} />}
      </ListCard>
      {open && <MessageDialog message={open} onClose={() => setOpenId(null)} />}
    </div>
  )
}

function MessageDialog({ message: m, onClose }: { message: Message; onClose: () => void }) {
  const { isAdmin } = useAccess()
  const resend = useSave(() => api<void>(`/email-outbox/${m.id}/resend`, { method: 'POST' }), [['/email-outbox']], onClose)
  const facts: [string, string | null][] = [
    ['Channel', channels[m.channel]], ['To', recipient(m)], ['Sent from', m.sentFrom], ['Started by', m.triggeredBy ?? 'System'], ['Created', time(m.createdAt)],
    ['Sent', m.sentAt && time(m.sentAt)], ['Attempts', String(m.attempts)], ['Attachment', m.attachmentName], ['WhatsApp message id', m.providerMessageId],
  ]
  return (
    <Modal title={m.subject} open onClose={onClose}>
      <div className="space-y-4">
        <DocumentStatus status={m.status} labels={statuses} />
        {m.lastError && m.status !== 2 && <Alert>{m.lastError}</Alert>}
        <dl className="grid gap-x-6 gap-y-3 text-sm sm:grid-cols-2">
          {facts.filter(([, value]) => value).map(([label, value]) => (
            <div key={label} className="min-w-0"><dt className="text-muted">{label}</dt><dd className="break-words text-ink">{value}</dd></div>
          ))}
        </dl>
        <div>
          <h3 className="mb-1.5 text-sm font-medium text-ink-2">Message</h3>
          {m.body
            ? <pre className="rounded-control bg-sunken p-3 font-sans text-sm break-words whitespace-pre-wrap text-ink-2">{m.body}</pre>
            : <p className="text-sm text-muted">Hidden, because it carries a private sign-in link.</p>}
        </div>
        {resend.problem && <Alert>{resend.problem.title}</Alert>}
        {isAdmin && m.canResend && <Button disabled={resend.isPending} onClick={() => resend.mutate(undefined)}>{resend.isPending ? 'Queuing…' : 'Send again'}</Button>}
      </div>
    </Modal>
  )
}
