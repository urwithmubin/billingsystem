import { usePrintDocument } from '../../lib/usePrintDocument'
import { date, money, qty } from '../../lib/format'
import { hasAddress, stateWithCode } from '../../lib/address'
import { taxColumns, taxTotals } from '../../lib/taxLines'
import { PageState } from '../../components/ui'
import { Banks, Block, Items, Meta, PartyBlock, PrintPage, Signatures, Totals, Words, type PrintColumn } from '../../print/PrintSheet'
import type { Invoice, InvoiceLine } from './salesTypes'

const sum = <T,>(rows: T[], f: (r: T) => number | undefined) => rows.reduce((s, r) => s + (f(r) ?? 0), 0)

/** Printable tax invoice, with the particulars CGST rule 46 asks for. */
export function InvoicePrintPage() {
  const query = usePrintDocument<Invoice>('/invoices')
  const invoice = query.data
  if (!invoice) return <PageState error={query.isError && 'This invoice could not be loaded.'} />
  const cancelled = invoice.status === 7
  const taxes = taxColumns(invoice.taxLines)
  const deductions = taxTotals(invoice.taxLines, 2)
  const customer = invoice.customer
  const days = Math.round((Date.parse(invoice.dueDate) - Date.parse(invoice.invoiceDate)) / 86_400_000)
  const codes = [...new Set(invoice.lines.map((l) => l.hsnSac ?? ''))]

  const columns: PrintColumn<InvoiceLine>[] = [
    { header: 'No.', cell: (l) => l.lineNo, align: 'center' },
    { header: 'Description', cell: (l) => <>{l.description}{!!l.discountAmount && <small>Discount {money(l.discountAmount)}</small>}</>, grow: true, total: 'Total' },
    { header: 'HSN/SAC', cell: (l) => l.hsnSac, optional: true },
    { header: 'Quantity', cell: (l) => `${qty(l.quantity)} ${l.uomCode ?? ''}`, align: 'right' },
    { header: 'Rate', cell: (l) => money(l.rate), align: 'right' },
    { header: 'Taxable', cell: (l) => money(l.taxableAmount), align: 'right', total: money(invoice.taxableTotal) },
    ...taxes.map((t): PrintColumn<InvoiceLine> => ({
      header: <>{t.name}{t.rate != null && <small>{t.rate}%</small>}</>,
      cell: (l) => <>{t.lineRate(l.lineNo!) != null && money(t.amount([l.lineNo!]))}{t.rate == null && t.lineRate(l.lineNo!) != null && <small>{t.lineRate(l.lineNo!)}%</small>}</>,
      align: 'right', total: money(t.total),
    })),
    { header: 'Amount', cell: (l) => money(l.lineTotal), align: 'right', total: money(invoice.grossTotal) },
  ]

  return (
    <PrintPage back={{ to: `/sales/invoices/${invoice.id}`, label: 'Back to invoice' }} companyIds={[invoice.companyId]}
      title={cancelled ? 'Cancelled tax invoice' : 'Tax invoice'} aside={invoice.invoiceNo ? 'Original for recipient' : undefined}
      footer={invoice.invoiceNo ?? 'Draft invoice'} stamp={cancelled ? 'Cancelled' : !invoice.invoiceNo && 'Draft'}>
      <Meta rows={[
        ['Invoice number', invoice.invoiceNo ?? 'Draft'], ['Invoice date', date(invoice.invoiceDate)], ['Due date', date(invoice.dueDate)],
        ['Place of supply', stateWithCode(invoice.placeOfSupply)], ['Your PO / WO', invoice.customerReference], ['Project', invoice.projectCode],
        ['Payment terms', days > 0 ? `${days} days` : 'Due on invoice date'], ['Delivery challan', invoice.challans?.map((c) => c.number).join(', ')], ['E-way bill', invoice.ewayBill?.number],
        ['Tax payable on reverse charge', invoice.additionTotal > 0 && 'No'],
      ]} />
      {customer && (
        <div className="parties">
          <PartyBlock title="Bill to" party={customer} />
          <PartyBlock title="Ship to" party={customer} address={hasAddress(customer.shippingAddress) ? customer.shippingAddress! : customer.address} brief />
        </div>
      )}
      <Items rows={invoice.lines} columns={columns} dense={invoice.grossTotal >= 1e7} total />
      <div className="after keep">
        <div>
          <Words title="Invoice total in words" amount={invoice.grossTotal} />
          {taxes.length > 0 && (
            <Block title="Tax summary by HSN/SAC">
              <table className="mini">
                <thead><tr><th>HSN/SAC</th><th className="right">Taxable</th>{taxes.map((t) => <th key={t.name} className="right">{t.name}{t.rate != null && ` ${t.rate}%`}</th>)}<th className="right">Total tax</th></tr></thead>
                <tbody>
                  {codes.map((c) => {
                    const lines = invoice.lines.filter((l) => (l.hsnSac ?? '') === c)
                    const nos = lines.map((l) => l.lineNo!)
                    return (
                      <tr key={c}>
                        <td>{c || 'Not given'}</td><td className="right">{money(sum(lines, (l) => l.taxableAmount))}</td>
                        {taxes.map((t) => <td key={t.name} className="right">{money(t.amount(nos))}</td>)}
                        <td className="right">{money(sum(taxes, (t) => t.amount(nos)))}</td>
                      </tr>
                    )
                  })}
                </tbody>
              </table>
            </Block>
          )}
        </div>
        <Totals rows={[
          ['Taxable value', money(invoice.taxableTotal)],
          ...taxTotals(invoice.taxLines, 1).map((t): [string, string] => [t.label, money(t.amount)]),
          ['Invoice total', `₹${money(invoice.grossTotal)}`, deductions.length ? 'mid' : 'grand'],
          ...deductions.map((t): [string, string] => [t.label, money(t.amount)]),
          deductions.length > 0 && ['Net payable', `₹${money(invoice.netTotal)}`, 'grand'],
        ]} />
      </div>
      {cancelled ? invoice.cancelReason && <Block ruled title="Reason for cancellation"><p>{invoice.cancelReason}</p></Block> : <Banks accounts={invoice.bankAccounts} />}
      {invoice.terms && <Block ruled title="Terms"><p>{invoice.terms}</p></Block>}
      <Signatures labels={['Received by (name, signature and stamp)']} companyId={invoice.companyId} />
    </PrintPage>
  )
}
