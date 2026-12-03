import { useQuery } from '@tanstack/react-query'
import { api } from '../../lib/api'
import { money } from '../../lib/format'
import { useUrlFilters } from '../../components/ListFilters'
import { DataTable } from '../../components/DataTable'
import { Card, Field, Input } from '../../components/ui'
import { ReportHeader, Totals } from './ReportHeader'

type Row = {
  employeeCode: string; employeeName: string; department: string | null; travelRequests: number; travelEstimated: number; advancesPaid: number
  advancesOpen: number; expensesClaimed: number; reimbursed: number; reimbursementPending: number
}

/** Travel, advance and reimbursement report per employee (PRD section 29). */
export function EmployeeClaimsPage() {
  const filters = useUrlFilters()
  const query = new URLSearchParams()
  for (const key of ['from', 'to']) if (filters.get(key)) query.set(key, filters.get(key))
  const path = `/reports/employee-claims?${query}`
  const rows = useQuery({ queryKey: ['employee-claims', path], queryFn: () => api<Row[]>(path) })
  const sum = (f: (r: Row) => number) => money((rows.data ?? []).reduce((s, r) => s + f(r), 0))

  return (
    <div className="space-y-6">
      <ReportHeader title="Travel, advances and reimbursements" subtitle="Per employee: approved travel, advances paid and still open, expenses claimed and what has been reimbursed." path={path} fileName="employee-claims" />
      <div className="flex flex-wrap items-end gap-3 print:hidden">
        <Field label="From"><Input type="date" value={filters.get('from')} onChange={(e) => filters.set('from', e.target.value)} /></Field>
        <Field label="To"><Input type="date" value={filters.get('to')} onChange={(e) => filters.set('to', e.target.value)} /></Field>
      </div>
      <Card title={rows.data ? `${rows.data.length} employees` : 'Loading…'}>
        <DataTable
          rows={rows.data?.map((r) => ({ ...r, id: r.employeeCode }))}
          loading={rows.isLoading}
          empty="No travel, advances or claims in this period."
          columns={[
            { header: 'Employee', cell: (r) => <span><span className="font-medium">{r.employeeName}</span><span className="block text-xs text-slate-500">{r.employeeCode}{r.department ? ` · ${r.department}` : ''}</span></span> },
            { header: 'Trips', cell: (r) => r.travelRequests, className: 'text-right hidden md:table-cell' },
            { header: 'Travel estimate', cell: (r) => money(r.travelEstimated), className: 'text-right hidden lg:table-cell' },
            { header: 'Advances paid', cell: (r) => money(r.advancesPaid), className: 'text-right' },
            { header: 'Advances open', cell: (r) => <span className={r.advancesOpen > 0 ? 'font-medium text-amber-800' : ''}>{money(r.advancesOpen)}</span>, className: 'text-right' },
            { header: 'Expenses claimed', cell: (r) => money(r.expensesClaimed), className: 'text-right' },
            { header: 'Reimbursed', cell: (r) => money(r.reimbursed), className: 'text-right hidden md:table-cell' },
            { header: 'Reimbursement pending', cell: (r) => money(r.reimbursementPending), className: 'text-right' },
          ]}
        />
        {rows.data && rows.data.length > 0 && (
          <Totals cells={[['Advances paid', sum((r) => r.advancesPaid)], ['Advances open', sum((r) => r.advancesOpen)], ['Expenses claimed', sum((r) => r.expensesClaimed)],
            ['Reimbursed', sum((r) => r.reimbursed)], ['Pending', sum((r) => r.reimbursementPending)]]} />
        )}
      </Card>
    </div>
  )
}
