import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { api } from '../../lib/api'
import type { Paged } from '../../lib/types'
import { DataTable, Pager } from '../../components/DataTable'
import { Card, Input, Select } from '../../components/ui'

type AuditEvent = { id: string; entityType: string; entityId: string; action: string; userId: string | null; occurredAt: string; ipAddress: string | null; changes: string | null; remarks: string | null }

const actions = ['', 'CREATE', 'UPDATE', 'DELETE', 'SUBMIT', 'APPROVE', 'REJECT', 'RETURN', 'POST', 'CANCEL', 'PAY']

export function AuditPage() {
  const [filters, setFilters] = useState({ entityType: '', action: '', page: 1 })
  const query = new URLSearchParams({ entityType: filters.entityType, action: filters.action, page: String(filters.page), pageSize: '50' })
  const events = useQuery({ queryKey: ['audit', filters], queryFn: () => api<Paged<AuditEvent>>(`/audit-events?${query}`) })
  const [open, setOpen] = useState<string | null>(null)

  return (
    <div className="space-y-6">
      <h1 className="text-2xl font-semibold text-slate-900">Audit trail</h1>
      <Card
        title={`${events.data?.total ?? ''} events`}
        actions={
          <div className="flex gap-2">
            <Input placeholder="Entity, e.g. Company" value={filters.entityType} onChange={(e) => setFilters({ ...filters, entityType: e.target.value, page: 1 })} className="w-40" />
            <Select value={filters.action} onChange={(e) => setFilters({ ...filters, action: e.target.value, page: 1 })} className="w-32">
              {actions.map((a) => <option key={a} value={a}>{a || 'All actions'}</option>)}
            </Select>
          </div>
        }
      >
        <DataTable
          rows={events.data?.items}
          loading={events.isLoading}
          onRowClick={(e) => setOpen(open === e.id ? null : e.id)}
          columns={[
            { header: 'When', cell: (e) => new Date(e.occurredAt).toLocaleString(), className: 'whitespace-nowrap' },
            { header: 'Action', cell: (e) => <span className="font-medium">{e.action}</span> },
            { header: 'Entity', cell: (e) => e.entityType },
            {
              header: 'Changes',
              cell: (e) => open === e.id
                ? <pre className="max-w-xl overflow-x-auto text-xs whitespace-pre-wrap">{e.changes ? JSON.stringify(JSON.parse(e.changes), null, 2) : e.remarks}</pre>
                : <span className="text-xs text-slate-500">{e.changes ? `${Object.keys(JSON.parse(e.changes)).length} fields · click to view` : e.remarks}</span>,
            },
          ]}
        />
        {events.data && <Pager page={filters.page} pageSize={events.data.pageSize} total={events.data.total} onPage={(page) => setFilters({ ...filters, page })} />}
      </Card>
    </div>
  )
}
