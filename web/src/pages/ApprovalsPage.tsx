import { useQuery } from '@tanstack/react-query'
import { Link, useNavigate } from 'react-router-dom'
import { api } from '../lib/api'
import { money } from '../lib/format'
import { DataTable } from '../components/DataTable'
import { Card } from '../components/ui'

type Task = { id: string; kind: number; documentId: string; documentNo: string | null; summary: string; amount: number; level: number; levelName: string; submittedByName: string | null; submittedAt: string; escalatedAt?: string | null }

export const approvalKinds: Record<number, { label: string; path: (id: string) => string }> = {
  1: { label: 'Invoice', path: (id) => `/sales/invoices/${id}` },
  2: { label: 'Expense', path: (id) => `/expenses/${id}` },
  3: { label: 'Travel request', path: (id) => `/travel/${id}` },
  4: { label: 'Advance', path: (id) => `/advances/${id}` },
  5: { label: 'Reimbursement', path: (id) => `/reimbursements/${id}` },
}

export function ApprovalsPage() {
  const navigate = useNavigate()
  const tasks = useQuery({ queryKey: ['approvals', 'inbox'], queryFn: () => api<Task[]>('/approvals/inbox') })
  return (
    <div className="space-y-6">
      <div className="flex flex-wrap items-end justify-between gap-3">
        <h1 className="text-2xl font-semibold text-slate-900">Waiting for my approval</h1>
        <Link to="/account#delegation" className="text-sm font-medium text-brand-700 hover:underline">Going on leave? Hand over your approvals →</Link>
      </div>
      <Card title={tasks.data ? `${tasks.data.length} waiting` : ''}>
        <DataTable
          rows={tasks.data}
          loading={tasks.isLoading}
          empty="Nothing is waiting for you."
          onRowClick={(t) => navigate(approvalKinds[t.kind].path(t.documentId))}
          columns={[
            { header: 'Type', cell: (t) => approvalKinds[t.kind]?.label },
            { header: 'Number', cell: (t) => <span className="font-medium text-brand-700">{t.documentNo ?? '–'}</span> },
            { header: 'Summary', cell: (t) => <span>{t.summary}{t.escalatedAt && <span className="ml-2 rounded bg-amber-100 px-1.5 py-0.5 text-xs font-medium text-amber-800">Escalated</span>}</span> },
            { header: 'Level', cell: (t) => `${t.level} · ${t.levelName}`, className: 'hidden md:table-cell' },
            { header: 'From', cell: (t) => t.submittedByName ?? '–', className: 'hidden md:table-cell' },
            { header: 'Waiting since', cell: (t) => new Date(t.submittedAt).toLocaleDateString('en-IN', { day: '2-digit', month: 'short' }), className: 'hidden lg:table-cell' },
            { header: 'Amount', cell: (t) => money(t.amount), className: 'text-right' },
          ]}
        />
      </Card>
    </div>
  )
}
