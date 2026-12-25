import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { api } from '../../lib/api'
import { count } from '../../lib/format'
import type { Paged } from '../../lib/types'
import { DataTable, Pager } from '../../components/DataTable'
import { Input, ListCard, PageHeader, Select } from '../../components/ui'

type AuditEvent = { id: string; entityType: string; entityId: string; action: string; userId: string | null; occurredAt: string; ipAddress: string | null; changes: string | null; remarks: string | null }

const actions = ['', 'CREATE', 'UPDATE', 'DELETE', 'SUBMIT', 'APPROVE', 'REJECT', 'RETURN', 'POST', 'CANCEL', 'PAY']

export function AuditPage() {
  const [filters, setFilters] = useState({ entityType: '', action: '', page: 1 })
  const query = new URLSearchParams({ entityType: filters.entityType, action: filters.action, page: String(filters.page), pageSize: '50' })
  const events = useQuery({ queryKey: ['audit', filters], queryFn: () => api<Paged<AuditEvent>>(`/audit-events?${query}`) })
  const [open, setOpen] = useState<string | null>(null)

  return (
    <div className="space-y-6">
      <PageHeader title="Audit trail" />
      <ListCard
        filters={<>
          <Input aria-label="Entity" placeholder="Entity, e.g. Company" value={filters.entityType} onChange={(e) => setFilters({ ...filters, entityType: e.target.value, page: 1 })} className="w-52" />
          <Select aria-label="Action" value={filters.action} onChange={(e) => setFilters({ ...filters, action: e.target.value, page: 1 })} className="w-36">
            {actions.map((a) => <option key={a} value={a}>{a || 'All actions'}</option>)}
          </Select>
        </>}
        count={events.data && count(events.data.total, 'event')}
      >
        <DataTable
          rows={events.data?.items}
          loading={events.isLoading} error={events.isError}
          onRowClick={(e) => setOpen(open === e.id ? null : e.id)}
          columns={[
            { header: 'When', cell: (e) => new Date(e.occurredAt).toLocaleString(), className: 'whitespace-nowrap' },
            { header: 'Action', cell: (e) => <span className="font-medium">{e.action}</span> },
            { header: 'Entity', cell: (e) => e.entityType },
            {
              header: 'Changes',
              cell: (e) => open === e.id
                ? <pre className="max-w-xl overflow-x-auto text-xs whitespace-pre-wrap">{e.changes ? JSON.stringify(JSON.parse(e.changes), null, 2) : e.remarks}</pre>
                : <span className="text-xs text-muted">{e.changes ? `${Object.keys(JSON.parse(e.changes)).length} fields` : e.remarks}</span>,
            },
          ]}
        />
        {events.data && <Pager page={filters.page} pageSize={events.data.pageSize} total={events.data.total} onPage={(page) => setFilters({ ...filters, page })} />}
      </ListCard>
    </div>
  )
}
