import { useQuery } from '@tanstack/react-query'
import { useDeferredValue, useState } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { api } from '../lib/api'
import type { Company, Paged } from '../lib/types'
import { Button, Card, Input, Modal, StatusBadge } from '../components/ui'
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
  const pages = query.data ? Math.max(1, Math.ceil(query.data.total / query.data.pageSize)) : 1

  return (
    <div className="space-y-6">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <h1 className="text-2xl font-semibold text-slate-900">Companies</h1>
        <Button onClick={() => setCreating(true)}>New company</Button>
      </div>
      <Card
        title={query.data ? `${query.data.total} ${query.data.total === 1 ? 'company' : 'companies'}` : 'Companies'}
        actions={<Input placeholder="Search code or name" value={search} onChange={(e) => { setSearch(e.target.value); setPage(1) }} className="w-48 sm:w-64" />}
      >
        <div className="-m-5 overflow-x-auto">
          <table className="w-full text-left text-sm">
            <thead className="bg-slate-50 text-xs tracking-wide text-slate-500 uppercase">
              <tr>
                <th className="px-5 py-2.5 font-medium">Code</th>
                <th className="px-5 py-2.5 font-medium">Legal name</th>
                <th className="hidden px-5 py-2.5 font-medium md:table-cell">GSTIN</th>
                <th className="px-5 py-2.5 text-right font-medium">Branches</th>
                <th className="px-5 py-2.5 font-medium">Status</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-slate-100">
              {query.data?.items.map((c) => (
                <tr key={c.id} className="hover:bg-slate-50">
                  <td className="px-5 py-3 font-medium"><Link to={`/companies/${c.id}`} className="text-brand-600 hover:underline">{c.code}</Link></td>
                  <td className="px-5 py-3">{c.legalName}</td>
                  <td className="hidden px-5 py-3 text-slate-500 md:table-cell">{c.taxRegistrationNo ?? '–'}</td>
                  <td className="px-5 py-3 text-right tabular-nums">{c.branchCount}</td>
                  <td className="px-5 py-3"><StatusBadge active={c.status === 1} /></td>
                </tr>
              ))}
              {query.data?.items.length === 0 && (
                <tr><td colSpan={5} className="px-5 py-8 text-center text-slate-500">No companies found.</td></tr>
              )}
              {query.isLoading && (
                <tr><td colSpan={5} className="px-5 py-8 text-center text-slate-500">Loading…</td></tr>
              )}
            </tbody>
          </table>
        </div>
        {pages > 1 && (
          <div className="mt-8 flex items-center justify-end gap-2 text-sm">
            <Button variant="secondary" disabled={page <= 1} onClick={() => setPage(page - 1)}>Previous</Button>
            <span className="text-slate-500">Page {page} of {pages}</span>
            <Button variant="secondary" disabled={page >= pages} onClick={() => setPage(page + 1)}>Next</Button>
          </div>
        )}
      </Card>
      <Modal title="New company" open={creating} onClose={() => setCreating(false)}>
        <CompanyForm onSaved={(c) => navigate(`/companies/${c.id}`)} />
      </Modal>
    </div>
  )
}
