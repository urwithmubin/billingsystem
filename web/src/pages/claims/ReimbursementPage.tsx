import { useQuery } from '@tanstack/react-query'
import { Link, useParams } from 'react-router-dom'
import { api } from '../../lib/api'
import { useAccess } from '../../lib/access'
import { date, money } from '../../lib/format'
import { Card } from '../../components/ui'
import { claimKinds, type Reimbursement } from './claimTypes'
import { ClaimFooter, ClaimToolbar, useClaim } from './ClaimWorkflow'

const kind = claimKinds.reimbursements

export function ReimbursementPage() {
  const { id } = useParams()
  const claim = useQuery({ queryKey: [kind.api, id], queryFn: () => api<Reimbursement>(`${kind.api}/${id}`) })
  if (!claim.data) return <p className="text-sm text-slate-500">{claim.isError ? 'This reimbursement could not be loaded.' : 'Loading…'}</p>
  return <Detail key={claim.data.header.rowVersion} doc={claim.data} />
}

function Detail({ doc }: { doc: Reimbursement }) {
  const { can } = useAccess()
  const claim = useClaim<Reimbursement>(kind, doc, null)
  const h = doc.header
  const editable = h.status === 1 && can('expenses.manage')
  return (
    <form onSubmit={(e) => e.preventDefault()} className="space-y-6">
      <ClaimToolbar kind={kind} doc={doc} claim={claim} editable={editable} canPay subtitle={`${h.employeeName} · ₹${money(doc.amount)}`} />
      <Card title="Claim">
        <dl className="grid gap-4 text-sm sm:grid-cols-3">
          <div><dt className="text-slate-500">Employee</dt><dd>{h.employeeCode} · {h.employeeName}</dd></div>
          <div><dt className="text-slate-500">Date</dt><dd>{date(h.documentDate)}</dd></div>
          <div><dt className="text-slate-500">Project</dt><dd>{h.projectCode ?? '–'}</dd></div>
          <div>
            <dt className="text-slate-500">For</dt>
            <dd>
              {doc.expenseId && <>Expense <Link className="text-brand-700 hover:underline" to={`/expenses/${doc.expenseId}`}>{doc.expenseNo}</Link></>}
              {doc.advanceId && <>Expenses beyond advance <Link className="text-brand-700 hover:underline" to={`/advances/${doc.advanceId}`}>{doc.advanceNo}</Link></>}
            </dd>
          </div>
          <div><dt className="text-slate-500">Amount</dt><dd className="font-semibold">₹{money(doc.amount)}</dd></div>
          {h.remarks && <div><dt className="text-slate-500">Remarks</dt><dd>{h.remarks}</dd></div>}
        </dl>
      </Card>
      <ClaimFooter kind={kind} doc={doc} />
    </form>
  )
}
