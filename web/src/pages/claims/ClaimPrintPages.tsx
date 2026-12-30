import type { ReactNode } from 'react'
import { usePrintDocument } from '../../lib/usePrintDocument'
import { date, money } from '../../lib/format'
import { taxTotals } from '../../lib/taxLines'
import { PageState } from '../../components/ui'
import { AmountBlock, Block, Items, KeyValues, Meta, PartyBlock, PrintPage, Signatures, Totals, Words } from '../../print/PrintSheet'
import { claimKinds, claimStatuses, payoutModes, type Advance, type ClaimHeader, type ClaimKind, type Expense, type Reimbursement, type Travel } from './claimTypes'

const Employee = ({ title, h }: { title: string; h: ClaimHeader }) => (
  <section className="party">
    <h3>{title}</h3>
    <p className="name">{h.employeeName}</p>
    <KeyValues rows={[['Code', h.employeeCode], ['Department', h.employeeDepartment], ['Designation', h.employeeDesignation]]} />
  </section>
)

const paidBy = (h: ClaimHeader) => h.paidOn && `Paid on ${date(h.paidOn)}${h.paymentMode ? ` by ${payoutModes[h.paymentMode].toLowerCase()}` : ''}${h.paymentReference ? `, reference ${h.paymentReference}` : ''}.`

/** What every claim document prints around its own content. */
function ClaimSheet({ kind, h, title, signs, children }: { kind: ClaimKind; h: ClaimHeader; title: string; signs: string[]; children: ReactNode }) {
  const reason = h.status === 4 ? h.rejectReason : h.status === 8 ? h.cancelReason : null
  return (
    <PrintPage back={{ to: `${kind.route}/${h.id}`, label: `Back to ${kind.singular}` }} companyIds={[h.companyId]} title={title} footer={h.documentNo ?? `Draft ${kind.singular}`}
      stamp={h.status === 8 ? 'Cancelled' : h.status === 4 ? 'Rejected' : h.status === 1 ? 'Draft' : h.status === 2 && 'Not approved'}>
      {children}
      {reason && <Block ruled title={h.status === 4 ? 'Reason for rejection' : 'Reason for cancellation'}><p>{reason}</p></Block>}
      <Signatures labels={signs} companyId={h.companyId} />
    </PrintPage>
  )
}

const common = (h: ClaimHeader): [string, ReactNode][] => [['Project', h.projectCode], ['Status', claimStatuses[h.status].label], ['Approved on', h.approvedAt && date(h.approvedAt)]]

const Remarks = ({ text }: { text: string | null }) => text && <Block title="Remarks"><p>{text}</p></Block>

export function ExpensePrintPage() {
  const query = usePrintDocument<Expense>('/expenses')
  const e = query.data
  if (!e) return <PageState error={query.isError && 'This expense could not be loaded.'} />
  const h = e.header
  const vendor = e.payeeType === 2
  const deductions = taxTotals(e.taxLines, 2)
  const payments = e.payments ?? []
  const part = vendor && e.paidAmount > 0
  return (
    <ClaimSheet kind={claimKinds.expenses} h={h} title="Expense voucher" signs={['Prepared by', vendor ? 'Received by payee' : 'Received by employee']}>
      <Meta rows={[['Voucher number', h.documentNo ?? 'Draft'], ['Voucher date', date(h.documentDate)], ['Bill number', e.billNo], ['Against advance', e.advanceNo], ['Reimbursement', e.reimbursementNo], ...common(h)]} />
      <div className="parties">
        {vendor ? e.vendor && <PartyBlock title="Pay to" party={e.vendor} /> : <Employee title="Spent by employee" h={h} />}
        <AmountBlock title={vendor ? 'Net payable' : 'Net amount'} amount={e.netTotal} />
      </div>
      <Items rows={e.lines} total dense={e.grossTotal >= 1e7} columns={[
        { header: 'No.', cell: (_, i) => i + 1, align: 'center' },
        { header: 'Expense', cell: (l) => <>{l.description || l.categoryName}{l.description && <small>{l.categoryName}</small>}</>, grow: true, total: 'Total' },
        { header: 'Spent on', cell: (l) => l.spentOn && date(l.spentOn) },
        { header: 'Before tax', cell: (l) => money(l.amount), align: 'right', total: money(e.taxableTotal) },
        { header: 'GST', cell: (l) => money(l.taxAmount), align: 'right', total: money(e.taxTotal) },
        { header: 'Amount', cell: (l) => money(l.lineTotal), align: 'right', total: money(e.grossTotal) },
      ]} />
      <div className="after keep">
        <div>
          <Remarks text={h.remarks} />
          {payments.length > 0 && (
            <Block title="Payments made">
              <table className="mini">
                <thead><tr><th>Payment</th><th>Date</th><th>Mode and reference</th><th className="right">Amount</th></tr></thead>
                <tbody>{payments.map((p) => <tr key={p.id}><td>{p.paymentNo}</td><td>{date(p.paidOn)}</td><td>{[payoutModes[p.mode], p.reference].filter(Boolean).join(', ')}</td><td className="right">{money(p.amount)}</td></tr>)}</tbody>
              </table>
            </Block>
          )}
        </div>
        <Totals rows={[
          ['Before tax', money(e.taxableTotal)],
          ...taxTotals(e.taxLines, 1).map((t): [string, string] => [t.label, money(t.amount)]),
          deductions.length > 0 && ['Total', money(e.grossTotal), 'mid'],
          ...deductions.map((t): [string, string] => [t.label, money(t.amount)]),
          part ? ['Net payable', money(e.netTotal), 'mid'] : [vendor ? 'Net payable' : 'Net amount', `₹${money(e.netTotal)}`, 'grand'],
          part && ['Paid so far', money(e.paidAmount)],
          part && ['Balance to pay', `₹${money(e.balance)}`, 'grand'],
        ]} />
      </div>
    </ClaimSheet>
  )
}

export function AdvancePrintPage() {
  const query = usePrintDocument<Advance>('/advances')
  const a = query.data
  if (!a) return <PageState error={query.isError && 'This advance could not be loaded.'} />
  const h = a.header
  const settled = h.status === 6
  const claimed = a.expenses.reduce((s, e) => s + e.netTotal, 0)
  return (
    <ClaimSheet kind={claimKinds.advances} h={h} title="Employee advance voucher" signs={['Prepared by', 'Received by employee']}>
      <Meta rows={[['Advance number', h.documentNo ?? 'Draft'], ['Request date', date(h.documentDate)], ['Needed by', a.requiredBy && date(a.requiredBy)], ['Travel request', a.travelRequestNo], ...common(h), ['Settled on', a.settledOn && date(a.settledOn)]]} />
      <div className="parties"><Employee title="Paid to employee" h={h} /><AmountBlock title={h.paidOn ? 'Advance paid' : 'Advance requested'} amount={a.amount} /></div>
      <Block ruled={a.expenses.length === 0} title="Purpose"><p>{a.purpose}</p></Block>
      {a.expenses.length > 0 && (
        <Items rows={a.expenses} total columns={[
          { header: 'No.', cell: (_, i) => i + 1, align: 'center' },
          { header: 'Expense claimed against this advance', cell: (e) => e.expenseNo ?? 'Draft', grow: true, total: 'Total claimed' },
          { header: 'Date', cell: (e) => date(e.expenseDate) },
          { header: 'Status', cell: (e) => claimStatuses[e.status].label },
          { header: 'Amount', cell: (e) => money(e.netTotal), align: 'right', total: money(claimed) },
        ]} />
      )}
      {(settled || h.paidOn || h.remarks) && (
        <div className="after keep">
          <div>{h.paidOn && <Block title="Payment"><p>{paidBy(h)}</p></Block>}<Remarks text={h.remarks} /></div>
          {settled && <Totals rows={[
            ['Advance paid', money(a.amount)], ['Less expenses adjusted', money(a.settledExpenses)],
            a.additionalAmount > 0 ? ['Payable to employee', `₹${money(a.additionalAmount)}`, 'grand'] : ['Returned by employee', `₹${money(a.refundAmount)}`, 'grand'],
          ]} />}
        </div>
      )}
    </ClaimSheet>
  )
}

export function TravelPrintPage() {
  const query = usePrintDocument<Travel>('/travel-requests')
  const t = query.data
  if (!t) return <PageState error={query.isError && 'This travel request could not be loaded.'} />
  const h = t.header
  return (
    <ClaimSheet kind={claimKinds.travel} h={h} title="Travel request" signs={['Requested by']}>
      <Meta rows={[['Request number', h.documentNo ?? 'Draft'], ['Request date', date(h.documentDate)], ...common(h)]} />
      <div className="parties"><Employee title="Employee" h={h} /><AmountBlock title="Estimated cost" amount={t.estimatedCost} /></div>
      <Items rows={[t]} columns={[
        { header: 'Purpose of travel', cell: () => t.purpose, grow: true },
        { header: 'From', cell: () => t.fromLocation }, { header: 'To', cell: () => t.toLocation },
        { header: 'Departing', cell: () => date(t.departOn) }, { header: 'Returning', cell: () => date(t.returnOn) },
      ]} />
      <div className="after keep">
        <div><Remarks text={h.remarks} /></div>
        <Totals rows={[['Advances raised for this trip', money(t.advancedAmount)], ['Estimated cost', `₹${money(t.estimatedCost)}`, 'grand']]} />
      </div>
    </ClaimSheet>
  )
}

export function ReimbursementPrintPage() {
  const query = usePrintDocument<Reimbursement>('/reimbursements')
  const r = query.data
  if (!r) return <PageState error={query.isError && 'This reimbursement could not be loaded.'} />
  const h = r.header
  return (
    <ClaimSheet kind={claimKinds.reimbursements} h={h} title="Reimbursement voucher" signs={['Prepared by', 'Received by employee']}>
      <Meta rows={[['Claim number', h.documentNo ?? 'Draft'], ['Claim date', date(h.documentDate)], ...common(h)]} />
      <div className="parties"><Employee title="Pay to employee" h={h} /><AmountBlock title={h.paidOn ? 'Amount paid' : 'Amount claimed'} amount={r.amount} /></div>
      <Items rows={[r]} total columns={[
        { header: 'Claim for', cell: () => (r.advanceNo ? `Expenses beyond advance ${r.advanceNo}` : `Expense ${r.expenseNo ?? ''}`), grow: true, total: 'Total' },
        { header: 'Amount', cell: () => money(r.amount), align: 'right', total: money(r.amount) },
      ]} />
      <Words title="Amount in words" amount={r.amount} />
      {h.paidOn && <Block ruled title="Payment"><p>{paidBy(h)}</p></Block>}
      {h.remarks && <Block ruled title="Remarks"><p>{h.remarks}</p></Block>}
    </ClaimSheet>
  )
}
