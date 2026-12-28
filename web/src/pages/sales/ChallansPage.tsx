import { useNavigate } from 'react-router-dom'
import { api, json } from '../../lib/api'
import { useAccess } from '../../lib/access'
import { date, money } from '../../lib/format'
import { DocumentStatus } from '../../components/DocumentStatus'
import { RecordList } from '../../components/RecordList'
import { Button } from '../../components/ui'
import { challanStatuses, challanTypes, type ChallanRow } from './salesTypes'

const billable = (c: ChallanRow) => c.status === 2 || c.status === 3

export function ChallansPage() {
  const { can } = useAccess()
  const navigate = useNavigate()
  const manage = can('sales.orders.manage', 'sales.invoices.manage')
  return (
    <RecordList<ChallanRow>
      path="/delivery-challans" title="Delivery challans" noun={['challan', 'challans']} statuses={challanStatuses}
      to={(c) => `/sales/challans/${c.id}`} rowLabel={(c) => c.challanNo ?? 'draft challan'} search="Number, customer or vehicle"
      actions={manage && <Button type="button" icon="plus" onClick={() => navigate('/sales/challans/new')}>New delivery challan</Button>}
      link={can('sales.invoices.manage') ? {
        label: 'Create one invoice', to: (rows) => `/sales/invoices/new?challanIds=${rows.map((c) => c.id).join(',')}`,
        problem: (rows) => (!rows.every(billable) ? 'Pick only issued or delivered challans that have no invoice yet.' : new Set(rows.map((c) => c.customerCode)).size > 1 ? 'Pick challans of one customer to put them on one invoice.' : null),
      } : undefined}
      bulk={manage ? [
        { label: 'Issue drafts', fits: (c) => c.status === 1, run: (c) => api(`/delivery-challans/${c.id}/issue`, json({})), done: 'issued' },
        { label: 'Mark as delivered', fits: (c) => c.status === 2, run: (c) => api(`/delivery-challans/${c.id}/deliver`, json({})), done: 'marked as delivered' },
      ] : []}
      empty="No delivery challans yet. Make one when goods leave before their invoice, or without one, such as for job work."
      columns={[
        { key: 'date', header: 'Date', sortable: true, cell: (c) => date(c.challanDate), className: 'whitespace-nowrap hidden sm:table-cell' },
        { key: 'number', header: 'Challan number', sortable: true, main: true, cell: (c) => <span className="font-medium text-accent-700">{c.challanNo ?? 'Draft'}</span>, className: 'whitespace-nowrap' },
        { key: 'reference', header: 'Reference number', cell: (c) => c.referenceNo ?? '–', className: 'hidden lg:table-cell' },
        { key: 'customer', header: 'Customer name', sortable: true, cell: (c) => c.customerName, className: 'min-w-40' },
        { key: 'status', header: 'Status', cell: (c) => <DocumentStatus status={c.status} labels={challanStatuses} /> },
        { key: 'type', header: 'Purpose', extra: true, cell: (c) => challanTypes[c.challanType] },
        { key: 'order', header: 'Sales order', cell: (c) => c.customerOrderNo ?? '–', className: 'whitespace-nowrap hidden md:table-cell' },
        { key: 'invoice', header: 'Invoice', cell: (c) => c.invoiceNo ?? (c.status === 6 ? 'Draft' : '–'), className: 'whitespace-nowrap hidden md:table-cell' },
        { key: 'amount', header: 'Amount', sortable: true, cell: (c) => `₹${money(c.grossTotal)}`, className: 'text-right' },
      ]}
    />
  )
}
