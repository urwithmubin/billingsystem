import { useQuery } from '@tanstack/react-query'
import { useDeferredValue, useState } from 'react'
import { api } from '../../lib/api'
import { useAccess } from '../../lib/access'
import { count, date, money } from '../../lib/format'
import { DocumentStatus } from '../../components/DocumentStatus'
import { RecordList } from '../../components/RecordList'
import { Alert, Button, Modal, Notice, SearchInput } from '../../components/ui'
import { useNewEwayBill } from './useEwayBill'
import { ewayStatuses, type EwayBillRow, type EwayBillSource } from './salesTypes'

type Sources = { total: number; items: EwayBillSource[] }

/** Posted invoices and issued challans with goods and no e-way bill. */
function SourceDialog({ onClose }: { onClose: () => void }) {
  const [search, setSearch] = useState('')
  const term = useDeferredValue(search)
  const sources = useQuery({ queryKey: ['/eway-bills', 'sources', term], queryFn: () => api<Sources>(`/eway-bills/sources?search=${encodeURIComponent(term)}`) })
  const create = useNewEwayBill()
  return (
    <Modal title="New e-way bill" open onClose={onClose}>
      <div className="space-y-4">
        <p className="text-sm text-ink-2">Pick the document that travels with the goods: a posted invoice, or an issued delivery challan.</p>
        <SearchInput className="w-full" placeholder="Document number or customer" value={search} onChange={(e) => setSearch(e.target.value)} />
        {(create.problem || sources.isError) && <Alert>{create.problem?.title ?? 'The documents could not be loaded.'}</Alert>}
        {!sources.data && !sources.isError && <span role="status" aria-label="Loading" className="skeleton h-24 w-full" />}
        {sources.data && (
          <ul className="divide-y divide-rule border-y border-rule text-sm empty:hidden">
            {sources.data.items.map((s) => (
              <li key={s.invoiceId ?? s.challanId}>
                <button type="button" disabled={create.isPending} onClick={() => create.mutate({ invoiceId: s.invoiceId, challanId: s.challanId })}
                  className="row-link flex w-full flex-wrap items-center justify-between gap-x-4 gap-y-0.5 px-2 py-2.5 text-left disabled:opacity-55">
                  <span className="min-w-0"><span className="font-medium text-accent-700">{s.documentNo}</span><span className="block text-muted">{s.invoiceId ? 'Invoice' : 'Challan'}, {s.customerName}</span></span>
                  <span className="text-right tabular-nums">₹{money(s.value)}<span className="block text-muted">{date(s.documentDate)}</span></span>
                </button>
              </li>
            ))}
          </ul>
        )}
        {sources.data?.items.length === 0 && <p className="py-4 text-center text-sm text-muted">{term ? 'No document matches.' : 'Every posted invoice and issued challan with goods has its e-way bill.'}</p>}
        {sources.data && sources.data.total > sources.data.items.length && <p className="text-xs text-muted">Showing the newest {sources.data.items.length} of {sources.data.total}. Search to find an older one.</p>}
      </div>
    </Modal>
  )
}

export function EwayBillsPage() {
  const { can } = useAccess()
  const [picking, setPicking] = useState(false)
  const manage = can('sales.orders.manage', 'sales.invoices.manage')
  const due = useQuery({ queryKey: ['/eway-bills', 'due'], queryFn: () => api<Sources>('/eway-bills/sources?due=true') }).data?.total ?? 0
  return (
    <>
      <RecordList<EwayBillRow>
        path="/eway-bills" title="E-way bills" noun={['e-way bill', 'e-way bills']} statuses={ewayStatuses} byCustomer={false}
        to={(b) => `/sales/eway-bills/${b.id}`} rowLabel={(b) => b.ewayBillNo ?? b.documentNo} search="E-way bill, document, customer or vehicle"
        actions={manage && <Button type="button" icon="plus" onClick={() => setPicking(true)}>New e-way bill</Button>}
        bulk={manage ? [{ label: 'Delete drafts', fits: (b) => b.status === 1, run: (b) => api(`/eway-bills/${b.id}`, { method: 'DELETE' }), done: 'deleted', confirm: 'You can prepare them again from the invoice or challan.' }] : []}
        empty="No e-way bills yet. Goods worth more than ₹50,000 need one before they move."
        columns={[
          { key: 'date', header: 'Date', sortable: true, cell: (b) => date(b.documentDate), className: 'whitespace-nowrap hidden sm:table-cell' },
          { key: 'document', header: 'Document', main: true, cell: (b) => <span className="font-medium text-accent-700">{b.documentNo}</span>, className: 'whitespace-nowrap' },
          { key: 'number', header: 'E-way bill number', sortable: true, cell: (b) => b.ewayBillNo?.replace(/(\d{4})(?=\d)/g, '$1 ') ?? '–', className: 'whitespace-nowrap tabular-nums' },
          { key: 'customer', header: 'Customer name', sortable: true, cell: (b) => b.customerName, className: 'min-w-40' },
          { key: 'status', header: 'Status', cell: (b) => <DocumentStatus status={b.status} labels={ewayStatuses} /> },
          { key: 'validUntil', header: 'Valid until', sortable: true, cell: (b) => date(b.validUntil), className: 'whitespace-nowrap' },
          { key: 'vehicle', header: 'Vehicle', cell: (b) => b.vehicleNo ?? '–', className: 'whitespace-nowrap hidden md:table-cell' },
          { key: 'generated', header: 'Generated on', extra: true, cell: (b) => date(b.generatedOn), className: 'whitespace-nowrap' },
          { key: 'amount', header: 'Amount', sortable: true, cell: (b) => `₹${money(b.documentValue)}`, className: 'text-right' },
        ]}
      >
        {due > 0 && (
          <Notice tone="warn" action={manage && <button type="button" className="link shrink-0" onClick={() => setPicking(true)}>Choose one</button>}>
            {count(due, 'document')} above ₹50,000 with goods {due === 1 ? 'has' : 'have'} no e-way bill yet.
          </Notice>
        )}
      </RecordList>
      {picking && <SourceDialog onClose={() => setPicking(false)} />}
    </>
  )
}
