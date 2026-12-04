import { useQuery } from '@tanstack/react-query'
import { api } from '../lib/api'
import { Card } from './ui'

type Step = { level: number; action: number; userName: string | null; remarks: string | null; at: string; onBehalfOfName?: string | null }
const actions = ['', 'Submitted', 'Approved', 'Returned for correction', 'Cancelled', 'Rejected', 'Escalated']

/** Who submitted, approved or returned a document, level by level. */
export function ApprovalHistory({ kind, documentId, version }: { kind: string; documentId: string; version: number }) {
  const steps = useQuery({ queryKey: ['approval-history', kind, documentId, version], queryFn: () => api<Step[]>(`/approvals/history/${kind}/${documentId}`) })
  if (!steps.data?.length) return null
  return (
    <Card title="Approval history">
      <ol className="space-y-3 text-sm">
        {steps.data.map((s, i) => (
          <li key={i} className="flex flex-wrap gap-x-3">
            <span className="w-36 shrink-0 text-slate-500">{new Date(s.at).toLocaleString('en-IN', { dateStyle: 'medium', timeStyle: 'short' })}</span>
            <span>
              <span className="font-medium">{actions[s.action]}</span>
              {s.level > 0 && <span className="text-slate-500"> · level {s.level}</span>}
              {s.userName && <span className="text-slate-500"> · {s.userName}</span>}
              {s.onBehalfOfName && <span className="text-slate-500"> for {s.onBehalfOfName}</span>}
              {s.remarks && <span className="block text-slate-600">“{s.remarks}”</span>}
            </span>
          </li>
        ))}
      </ol>
    </Card>
  )
}
