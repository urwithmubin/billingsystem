import { useQuery } from '@tanstack/react-query'
import { useDeferredValue, useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { api } from '../../lib/api'
import type { Paged } from '../../lib/types'
import { useAccess } from '../../lib/access'
import { date, money } from '../../lib/format'
import { useList } from '../../lib/options'
import { DataTable, Pager } from '../../components/DataTable'
import { DocumentStatus } from '../../components/DocumentStatus'
import { useUrlFilters } from '../../components/ListFilters'
import { Button, LinkTabs, ListCard, PageHeader, SearchInput, Select, StatusTabs } from '../../components/ui'
import { claimKinds, claimStatuses, type ClaimKind, type ClaimSummary } from './claimTypes'

const tabs = [claimKinds.expenses, claimKinds.travel, claimKinds.advances, claimKinds.reimbursements]

/** One list screen for every expense-side document. People without expenses.view only ever see their own. */
export function ClaimsPage({ kind }: { kind: ClaimKind }) {
  const { can } = useAccess()
  const navigate = useNavigate()
  const [page, setPage] = useState(1)
  const [search, setSearch] = useState('')
  const term = useDeferredValue(search)
  const filters = useUrlFilters(() => setPage(1))
  const seesAll = can('expenses.view', 'expenses.approve', 'expenses.pay')
  const projects = useList('/projects')
  const query = new URLSearchParams({ search: term, page: String(page), pageSize: '25' })
  for (const key of ['status', 'projectId', 'mine', 'payeeType']) if (filters.get(key)) query.set(key, filters.get(key))
  const rows = useQuery({ queryKey: [kind.api, query.toString()], queryFn: () => api<Paged<ClaimSummary>>(`${kind.api}?${query}`) })
  const isExpense = kind.key === 'expenses'

  return (
    <div className="space-y-6">
      <PageHeader title={kind.title} actions={<>
        {can('expenses.manage') && kind.key !== 'reimbursements' && (
          <Button onClick={() => navigate(`${kind.route}/new`)}>New {kind.singular}</Button>
        )}
      </>} />
      <LinkTabs label="Expenses and claims" items={tabs.map((t) => ({ to: t.route, label: t.title }))} />
      {kind.key === 'reimbursements' && <p className="text-sm text-ink-2">To claim an approved expense, open it and choose “Claim reimbursement”. Expenses beyond an advance are claimed automatically when the advance is settled.</p>}
      <ListCard
        tabs={<StatusTabs labels={claimStatuses} value={filters.get('status')} onChange={(v) => filters.set('status', v)} />}
        search={<SearchInput placeholder="Number or name" value={search} onChange={(e) => { setSearch(e.target.value); setPage(1) }} />}
        filters={<>
          {seesAll && (
            <label className="flex items-center gap-2 px-1 text-sm"><input type="checkbox" checked={filters.get('mine') === 'true'} onChange={(e) => filters.set('mine', e.target.checked ? 'true' : '')} /> Only mine</label>
          )}
          {isExpense && seesAll && (
            <Select aria-label="Payee" className="w-36" value={filters.get('payeeType')} onChange={(e) => filters.set('payeeType', e.target.value)}>
              <option value="">All payees</option>
              <option value="1">Employees</option>
              <option value="2">Vendors</option>
            </Select>
          )}
            <Select aria-label="Project" className="w-40" value={filters.get('projectId')} onChange={(e) => filters.set('projectId', e.target.value)}>
              <option value="">All projects</option>
              {projects.map((p) => <option key={p.id} value={p.id}>{p.code}</option>)}
            </Select>
        </>}
        count={rows.data ? `${rows.data.total} ${kind.title.toLowerCase()}` : ''}
      >
        <DataTable
          rows={rows.data?.items}
          loading={rows.isLoading} error={rows.isError}
          onRowClick={(r) => navigate(`${kind.route}/${r.id}`)}
          empty={`No ${kind.title.toLowerCase()} yet.`}
          columns={[
            { header: 'Number', cell: (r) => <span className="font-medium text-accent-700">{r.documentNo ?? 'Draft'}</span> },
            { header: 'Date', cell: (r) => date(r.documentDate), className: 'whitespace-nowrap' },
            { header: isExpense ? 'Payee' : 'Employee', cell: (r) => r.payeeName ?? r.employeeName ?? '–' },
            { header: 'Details', cell: (r) => r.title, className: 'hidden md:table-cell' },
            { header: 'Project', cell: (r) => r.projectCode ?? '–', className: 'hidden lg:table-cell' },
            { header: kind.amountLabel, cell: (r) => money(r.amount), className: 'text-right' },
            { header: 'Status', cell: (r) => <DocumentStatus status={r.status} labels={claimStatuses} /> },
          ]}
        />
        {rows.data && <Pager page={page} pageSize={rows.data.pageSize} total={rows.data.total} onPage={setPage} />}
      </ListCard>
    </div>
  )
}
