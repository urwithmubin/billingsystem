import { useState } from 'react'
import { Link } from 'react-router-dom'
import { api, json } from '../../lib/api'
import { useAccess } from '../../lib/access'
import { useSave } from '../../lib/useSave'
import { date, today } from '../../lib/format'
import { DataTable } from '../../components/DataTable'
import { Alert, Badge, Button, Card, DialogFooter, Field, Modal, Notice, PageHeader, Textarea } from '../../components/ui'
import { figure, problemOf, useFinance } from './financeTypes'

type Year = {
  id: string; companyId: string; companyName: string; code: string; startDate: string; endDate: string; isClosed: boolean; netProfit: number; draftVouchers: number; unpostedInvoices: number; unapprovedExpenses: number
}

const waiting = (y: Year) => [
  y.draftVouchers && `${y.draftVouchers} draft voucher${y.draftVouchers === 1 ? '' : 's'}`, y.unpostedInvoices && `${y.unpostedInvoices} unposted invoice${y.unpostedInvoices === 1 ? '' : 's'}`,
  y.unapprovedExpenses && `${y.unapprovedExpenses} unapproved expense${y.unapprovedExpenses === 1 ? '' : 's'}`,
].filter(Boolean).join(', ')

/** Year end: see what is unfinished, then close the year so that nothing in it can change. */
export function FinancialYearsPage() {
  const { can } = useAccess()
  const years = useFinance<Year[]>('/years')
  const [acting, setActing] = useState<Year | null>(null)
  const [remarks, setRemarks] = useState('')
  const act = useSave(() => api(`/finance/years/${acting!.id}/${acting!.isClosed ? 'reopen' : 'close'}`, json({ remarks: remarks || null })), [['finance'], ['financial-years']], () => setActing(null))
  const manage = can('finance.accounts.manage')
  return (
    <div className="space-y-6">
      <PageHeader title="Year end" subtitle="Closing a year locks it: nothing can be posted to it or cancelled in it. Balances and profit carry forward by themselves, so no closing entry is needed." />
      <Card>
        {years.isError ? <Alert>{problemOf(years.error)}</Alert> : (
          <DataTable rows={years.data} loading={years.isLoading} empty="No financial years yet. Add them on the company's page."
            columns={[
              { header: 'Year', cell: (y) => <span className="font-medium text-ink">{y.code}</span> },
              { header: 'Company', cell: (y) => y.companyName, className: 'hidden md:table-cell' },
              { header: 'Period', cell: (y) => `${date(y.startDate)} to ${date(y.endDate)}`, className: 'whitespace-nowrap hidden lg:table-cell' },
              { header: 'Net profit', cell: (y) => <Link className="link" to={`/finance/profit-loss?${new URLSearchParams({ from: y.startDate, to: y.endDate, companyId: y.companyId })}`}>{figure(y.netProfit)}</Link>, className: 'text-right' },
              { header: 'Still to finish', cell: (y) => waiting(y) || <span className="text-muted">Nothing</span>, className: 'hidden md:table-cell' },
              { header: 'Status', cell: (y) => <Badge tone={y.isClosed ? 'good' : 'neutral'}>{y.isClosed ? 'Closed' : 'Open'}</Badge> },
              { header: '', cell: (y) => manage && (y.isClosed || y.endDate < today()) && (
                <Button variant="secondary" aria-label={`${y.isClosed ? 'Reopen' : 'Close'} ${y.code} of ${y.companyName}`} onClick={() => { act.setProblem(null); setRemarks(''); setActing(y) }}>{y.isClosed ? 'Reopen' : 'Close year'}</Button>
              ), className: 'text-right' },
            ]} />
        )}
      </Card>
      {acting && (
        <Modal title={`${acting.isClosed ? 'Reopen' : 'Close'} ${acting.code}`} open onClose={() => setActing(null)}>
          <div className="space-y-4">
            {acting.isClosed
              ? <p className="text-sm text-ink-2">Documents of {acting.companyName} dated in this year can be posted and cancelled again. The reason is kept in the audit trail.</p>
              : (
                <>
                  <p className="text-sm text-ink-2">{acting.companyName} will not be able to post or cancel anything dated {date(acting.startDate)} to {date(acting.endDate)}. You can reopen the year later.</p>
                  {waiting(acting) && <Notice tone="warn">Still to finish: {waiting(acting)}. {acting.draftVouchers > 0 ? 'Post or delete the draft vouchers first.' : 'They cannot be posted with a date in this year once it is closed.'}</Notice>}
                </>
              )}
            <Field label={acting.isClosed ? 'Reason' : 'Remarks'}><Textarea maxLength={500} value={remarks} onChange={(e) => setRemarks(e.target.value)} /></Field>
            {act.problem && <Alert>{act.problem.errors ? Object.values(act.problem.errors).flat().join(' ') : act.problem.title}</Alert>}
            <DialogFooter>
              <Button variant="secondary" onClick={() => setActing(null)}>Keep as it is</Button>
              <Button disabled={act.isPending || (acting.isClosed && !remarks.trim()) || (!acting.isClosed && acting.draftVouchers > 0)} onClick={() => act.mutate(undefined)}>{acting.isClosed ? 'Reopen year' : 'Close year'}</Button>
            </DialogFooter>
          </div>
        </Modal>
      )}
    </div>
  )
}
