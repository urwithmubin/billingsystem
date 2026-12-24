import { useQuery } from '@tanstack/react-query'
import { useDeferredValue, useState } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { api } from '../lib/api'
import type { Company, Paged } from '../lib/types'
import { DataTable, Pager } from '../components/DataTable'
import { Button, ListCard, Modal, PageHeader, SearchInput, StatusBadge } from '../components/ui'
import { CompanyForm } from './CompanyForm'

export function CompaniesPage() {
  const navigate = useNavigate()
  const [search, setSearch] = useState('')
  const [page, setPage] = useState(1)
  const [creating, setCreating] = useState(false)
  const term = useDeferredValue(search)
  const query = useQuery({
    queryKey: ['companies', term, page],
    queryFn: () => api<Paged<Company>>(`/companies?search=${encodeURIComponent(term)}&page=${page}&pageSize=25`),
  })

  return (
    <div className="space-y-6">
      <PageHeader title="Companies" actions={<Button icon="plus" onClick={() => setCreating(true)}>New company</Button>} />
      <ListCard
        search={<SearchInput placeholder="Search code or name" value={search} onChange={(e) => { setSearch(e.target.value); setPage(1) }} />}
        count={query.data && `${query.data.total} ${query.data.total === 1 ? 'company' : 'companies'}`}
      >
        <DataTable
          rows={query.data?.items}
          loading={query.isLoading} error={query.isError}
          empty={term ? 'No companies match.' : 'No companies yet.'}
          onRowClick={(c) => navigate(`/companies/${c.id}`)}
          columns={[
            { header: 'Code', cell: (c) => <Link to={`/companies/${c.id}`} className="link">{c.code}</Link> },
            { header: 'Legal name', cell: (c) => c.legalName },
            { header: 'GSTIN', cell: (c) => <span className="text-muted">{c.taxRegistrationNo ?? '–'}</span>, className: 'hidden md:table-cell' },
            { header: 'Branches', cell: (c) => c.branchCount, className: 'text-right' },
            { header: 'Status', cell: (c) => <StatusBadge active={c.status === 1} /> },
          ]}
        />
        {query.data && <Pager page={page} pageSize={query.data.pageSize} total={query.data.total} onPage={setPage} />}
      </ListCard>
      <Modal title="New company" open={creating} onClose={() => setCreating(false)}>
        <CompanyForm onSaved={(c) => navigate(`/companies/${c.id}`)} />
      </Modal>
    </div>
  )
}
