import { useNavigate } from 'react-router-dom'
import { api, json } from '../../lib/api'
import { useAccess } from '../../lib/access'
import { date, money } from '../../lib/format'
import { DocumentStatus } from '../../components/DocumentStatus'
import { RecordList } from '../../components/RecordList'
import { Button } from '../../components/ui'
import { orderStatuses, orderTypes, type OrderRow } from './salesTypes'

export function OrdersPage() {
  const { can } = useAccess()
  const navigate = useNavigate()
  const manage = can('sales.orders.manage')
  return (
    <RecordList<OrderRow>
      path="/customer-orders" title="Sales orders" noun={['order', 'orders']} statuses={orderStatuses}
      to={(o) => `/sales/orders/${o.id}`} rowLabel={(o) => o.orderNo ?? 'draft order'} search="Number, reference or customer"
      actions={manage && <Button type="button" icon="plus" onClick={() => navigate('/sales/orders/new')}>New sales order</Button>}
      bulk={manage ? [{ label: 'Activate drafts', fits: (o) => o.status === 1, run: (o) => api(`/customer-orders/${o.id}/activate`, json({})), done: 'activated' }] : []}
      empty="No sales orders yet. Make one here or from a quote. Customers' purchase orders and work orders are listed here too."
      columns={[
        { key: 'date', header: 'Date', sortable: true, cell: (o) => date(o.orderDate), className: 'whitespace-nowrap hidden sm:table-cell' },
        { key: 'number', header: 'Order number', sortable: true, main: true, cell: (o) => <span className="font-medium text-accent-700">{o.orderNo ?? 'Draft'}</span>, className: 'whitespace-nowrap' },
        { key: 'type', header: 'Type', cell: (o) => orderTypes[o.orderType], className: 'hidden lg:table-cell' },
        { key: 'reference', header: 'Customer reference', cell: (o) => o.customerReference || '–', className: 'hidden sm:table-cell' },
        { key: 'customer', header: 'Customer name', sortable: true, cell: (o) => o.customerName, className: 'min-w-40' },
        { key: 'status', header: 'Status', cell: (o) => <DocumentStatus status={o.status} labels={orderStatuses} /> },
        { key: 'expectedDelivery', header: 'Expected delivery', extra: true, cell: (o) => date(o.expectedDelivery), className: 'whitespace-nowrap' },
        { key: 'validTo', header: 'Valid to', extra: true, cell: (o) => date(o.validTo), className: 'whitespace-nowrap' },
        { key: 'project', header: 'Project', extra: true, cell: (o) => o.projectCode ?? '–' },
        { key: 'amount', header: 'Value before tax', sortable: true, cell: (o) => `₹${money(o.approvedValue)}`, className: 'text-right' },
        { key: 'billed', header: 'Billed', cell: (o) => `₹${money(o.billedAmount)}`, className: 'text-right' },
        { key: 'remaining', header: 'Left to bill', extra: true, cell: (o) => `₹${money(o.remainingValue)}`, className: 'text-right' },
      ]}
    />
  )
}
