import { useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { api, json } from '../../lib/api'
import { useAccess } from '../../lib/access'
import { date, money } from '../../lib/format'
import { DocumentStatus } from '../../components/DocumentStatus'
import { Icon } from '../../components/Icon'
import { ImportDialog } from '../../components/ImportDialog'
import { RecordList, type ListColumn } from '../../components/RecordList'
import { Button } from '../../components/ui'
import { CustomFieldsDialog, QuotePreferencesDialog } from './QuoteSettingsDialogs'
import { useQuoteSettings } from './useQuoteSettings'
import { quoteStatuses, type QuoteRow } from './salesTypes'

export function QuotesPage() {
  const { can } = useAccess()
  const navigate = useNavigate()
  const [dialog, setDialog] = useState<'import' | 'preferences' | 'fields' | null>(null)
  const settings = useQuoteSettings()
  const manage = can('sales.orders.manage', 'sales.invoices.manage')
  const add = manage && <Button type="button" icon="plus" onClick={() => navigate('/sales/quotes/new')}>New quote</Button>
  const custom = (settings.data?.customFields ?? []).filter((f) => f.isActive).map((f): ListColumn<QuoteRow> => ({
    key: `field-${f.id}`, header: f.label, extra: !f.showInList, cell: (q) => (f.type === 3 && q.customFields[f.id!] ? date(q.customFields[f.id!]) : q.customFields[f.id!] ?? '–'),
  }))

  return (
    <>
      <RecordList<QuoteRow>
        path="/quotes" title="Quotes" noun={['quote', 'quotes']} statuses={quoteStatuses}
        to={(q) => `/sales/quotes/${q.id}`} rowLabel={(q) => q.quoteNo} search="Number, reference or customer"
        actions={add}
        menu={manage ? [
          { label: 'Import quotes', icon: 'upload', onSelect: () => setDialog('import') },
          { label: 'Preferences', icon: 'gear', onSelect: () => setDialog('preferences') },
          { label: 'Manage custom fields', icon: 'tag', onSelect: () => setDialog('fields') },
        ] : []}
        bulk={manage ? [
          { label: 'Mark as sent', fits: (q) => q.status === 1, run: (q) => api(`/quotes/${q.id}/sent`, json({})), done: 'marked as sent' },
          { label: 'Delete drafts', fits: (q) => q.status === 1, run: (q) => api(`/quotes/${q.id}`, { method: 'DELETE' }), done: 'deleted', confirm: 'Deleted quotes cannot be brought back.' },
        ] : []}
        empty="No quotes yet. Make one to send a customer your prices, then turn it into a sales order or an invoice."
        columns={[
          { key: 'date', header: 'Date', sortable: true, cell: (q) => date(q.quoteDate), className: 'whitespace-nowrap hidden sm:table-cell' },
          {
            key: 'number', header: 'Quote number', sortable: true, main: true, className: 'whitespace-nowrap',
            cell: (q) => <span className="inline-flex items-center gap-2"><span className="font-medium text-accent-700">{q.quoteNo}</span>{q.emailed && <span title="E-mailed to the customer"><Icon name="mail" className="size-4 text-muted" /><span className="sr-only">E-mailed to the customer</span></span>}</span>,
          },
          { key: 'reference', header: 'Reference number', cell: (q) => q.referenceNo ?? '–', className: 'hidden sm:table-cell' },
          { key: 'customer', header: 'Customer name', sortable: true, cell: (q) => q.customerName, className: 'min-w-40' },
          { key: 'status', header: 'Status', cell: (q) => <DocumentStatus status={q.status} labels={quoteStatuses} /> },
          { key: 'validUntil', header: 'Valid until', sortable: true, extra: true, cell: (q) => date(q.validUntil), className: 'whitespace-nowrap' },
          { key: 'project', header: 'Project', extra: true, cell: (q) => q.projectCode ?? '–' },
          ...custom,
          { key: 'taxable', header: 'Before tax', extra: true, cell: (q) => money(q.taxableTotal), className: 'text-right' },
          { key: 'amount', header: 'Amount', sortable: true, cell: (q) => `₹${money(q.grossTotal)}`, className: 'text-right' },
        ]}
      />
      {dialog === 'import' && <ImportDialog path="/quotes" title="Quotes" onClose={() => setDialog(null)}
        help="Fill one row for each line. Rows with the same quote number make one quote. Quote numbers that already exist are skipped, never changed." />}
      {dialog === 'preferences' && settings.data && <QuotePreferencesDialog settings={settings.data} onClose={() => setDialog(null)} />}
      {dialog === 'fields' && settings.data && <CustomFieldsDialog settings={settings.data} onClose={() => setDialog(null)} />}
    </>
  )
}
