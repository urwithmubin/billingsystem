import { useQuery } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { api } from '../lib/api'
import { useAuth } from '../lib/auth'
import type { Company, Paged } from '../lib/types'
import { Card } from '../components/ui'

export function DashboardPage() {
  const { user } = useAuth()
  const companies = useQuery({ queryKey: ['companies', ''], queryFn: () => api<Paged<Company>>('/companies?pageSize=200') })
  const branchCount = companies.data?.items.reduce((sum, c) => sum + c.branchCount, 0)

  return (
    <div className="space-y-6">
      <div>
        <h1 className="text-2xl font-semibold text-slate-900">Welcome, {user?.displayName}</h1>
        <p className="text-sm text-slate-500">Financial dashboards arrive with invoices and expenses in milestones 2 and 3.</p>
      </div>
      <div className="grid gap-4 sm:grid-cols-3">
        <Kpi label="Companies" value={companies.data?.total} />
        <Kpi label="Branches" value={branchCount} />
        <Kpi label="Organization" value={user?.tenantCode} />
      </div>
      <Card title="Next step">
        <p className="text-sm text-slate-600">
          Set up your <Link to="/companies" className="font-medium text-brand-600 hover:underline">companies, branches and financial years</Link>.
        </p>
      </Card>
    </div>
  )
}

function Kpi({ label, value }: { label: string; value: string | number | undefined }) {
  return (
    <div className="rounded-lg border border-slate-200 bg-white p-4 shadow-xs">
      <p className="text-xs font-medium tracking-wide text-slate-500 uppercase">{label}</p>
      <p className="mt-1 text-2xl font-semibold text-brand-800">{value ?? '–'}</p>
    </div>
  )
}
