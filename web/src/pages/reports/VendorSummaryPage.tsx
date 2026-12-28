import { useQuery } from '@tanstack/react-query'
import { api } from '../../lib/api'
import { useList } from '../../lib/options'
import { count, money } from '../../lib/format'
import { useUrlFilters } from '../../components/ListFilters'
import { DataTable } from '../../components/DataTable'
import { Card, Field, Input, Select } from '../../components/ui'
import { ReportHeader } from './ReportHeader'
import type { VendorSummary } from './reportTypes'

/** Vendor-wise bills, tax, deductions, payments and material supplied (PRD section 23). */
export function VendorSummaryPage() {
  const filters = useUrlFilters()
  const projects = useList('/projects')
  const query = new URLSearchParams()
  for (const key of ['from', 'to', 'projectId']) if (filters.get(key)) query.set(key, filters.get(key))
  const rows = useQuery({ queryKey: ['vendor-summary', query.toString()], queryFn: () => api<VendorSummary[]>(`/reports/vendor-summary?${query}`) })

  const project = projects.find((p) => p.id === filters.get('projectId'))

  return (
    <div className="space-y-6">
      <ReportHeader title="Vendor summary" path={`/reports/vendor-summary?${query}`} fileName="vendor-summary" scope={project && `Project: ${project.code}, ${project.name}`} />
      <div className="filter-bar">
        <Field label="From"><Input type="date" value={filters.get('from')} onChange={(e) => filters.set('from', e.target.value)} /></Field>
        <Field label="To"><Input type="date" value={filters.get('to')} onChange={(e) => filters.set('to', e.target.value)} /></Field>
        <Field label="Project">
          <Select className="w-56" value={filters.get('projectId')} onChange={(e) => filters.set('projectId', e.target.value)}>
            <option value="">All projects</option>
            {projects.map((p) => <option key={p.id} value={p.id}>{p.code} · {p.name}</option>)}
          </Select>
        </Field>
      </div>
      <Card title={rows.data ? count(rows.data.length, 'vendor') : 'Vendors'}>
        <DataTable
          rows={rows.data?.map((r) => ({ ...r, id: r.vendorId }))}
          loading={rows.isLoading} error={rows.isError}
          empty="No vendor bills or material receipts in this period."
          columns={[
            { header: 'Vendor', cell: (r) => <span><span className="font-medium">{r.vendorCode}</span> <span className="text-muted">{r.vendorName}</span></span> },
            { header: 'Bills', cell: (r) => r.bills, className: 'text-right' },
            { header: 'Before tax', cell: (r) => money(r.taxable), className: 'text-right' },
            { header: 'GST', cell: (r) => money(r.tax), className: 'text-right hidden md:table-cell' },
            { header: 'TDS', cell: (r) => money(r.deducted), className: 'text-right hidden md:table-cell' },
            { header: 'Paid', cell: (r) => money(r.paid), className: 'text-right' },
            { header: 'To pay', cell: (r) => money(r.awaitingPayment), className: 'text-right' },
            { header: 'Pending approval', cell: (r) => money(r.awaitingApproval), className: 'text-right hidden lg:table-cell' },
            { header: 'Material received', cell: (r) => money(r.materialReceived), className: 'text-right hidden lg:table-cell' },
          ]}
        />
      </Card>
    </div>
  )
}
