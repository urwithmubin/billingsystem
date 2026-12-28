import { useState, type ReactNode } from 'react'
import { usePrintDocument } from '../../lib/usePrintDocument'
import { date, money, qty } from '../../lib/format'
import { hasAddress, stateWithCode } from '../../lib/address'
import { taxColumns, taxTotals } from '../../lib/taxLines'
import { PageState, Select } from '../../components/ui'
import { Block, Items, Meta, PartyBlock, PrintPage, Signatures, Totals, Words, type PrintColumn } from '../../print/PrintSheet'
import { useQuoteSettings } from './useQuoteSettings'
import { challanTypes, orderTypes, transportModes, type Challan, type CustomerOrder, type Quote, type SalesDocument, type SalesLine } from './salesTypes'

function Parties({ document: d, to }: { document: SalesDocument; to: string }) {
  if (!d.customer) return null
  return (
    <div className="parties">
      <PartyBlock title={to} party={d.customer} />
      <PartyBlock title="Deliver to" party={d.customer} address={hasAddress(d.shippingAddress) ? d.shippingAddress! : d.customer.address} brief />
    </div>
  )
}

/** The lines with their taxes, then the total in words beside the totals. */
function LinesAndTotals({ document: d, total }: { document: SalesDocument; total: string }) {
  const taxes = taxColumns(d.taxLines)
  const columns: PrintColumn<SalesLine>[] = [
    { header: 'No.', cell: (l) => l.lineNo, align: 'center' },
    { header: 'Description', cell: (l) => <>{l.description}{!!l.discountAmount && <small>Discount {money(l.discountAmount)}</small>}</>, grow: true, total: 'Total' },
    { header: 'HSN/SAC', cell: (l) => l.hsnSac, optional: true },
    { header: 'Quantity', cell: (l) => `${qty(l.quantity)} ${l.uomCode ?? ''}`, align: 'right' },
    { header: 'Rate', cell: (l) => money(l.rate), align: 'right' },
    { header: 'Taxable', cell: (l) => money(l.taxableAmount), align: 'right', total: money(d.taxableTotal) },
    ...taxes.map((t): PrintColumn<SalesLine> => ({
      header: <>{t.name}{t.rate != null && <small>{t.rate}%</small>}</>,
      cell: (l) => <>{t.lineRate(l.lineNo!) != null && money(t.amount([l.lineNo!]))}{t.rate == null && t.lineRate(l.lineNo!) != null && <small>{t.lineRate(l.lineNo!)}%</small>}</>,
      align: 'right', total: money(t.total),
    })),
    { header: 'Amount', cell: (l) => money(l.lineTotal), align: 'right', total: money(d.grossTotal) },
  ]
  return (
    <>
      <Items rows={d.lines} columns={columns} dense={d.grossTotal >= 1e7} total />
      <div className="after keep">
        <Words title={`${total} in words`} amount={d.grossTotal} />
        <Totals rows={[
          ['Taxable value', money(d.taxableTotal)],
          ...taxTotals(d.taxLines, 1).map((t): [string, string] => [t.label, money(t.amount)]),
          [total, `₹${money(d.grossTotal)}`, 'grand'],
        ]} />
      </div>
    </>
  )
}

export function QuotePrintPage() {
  const query = usePrintDocument<Quote>('/quotes')
  const settings = useQuoteSettings()
  const quote = query.data
  if (!quote || !settings.data) return <PageState error={(query.isError || settings.isError) && 'This quote could not be loaded.'} />
  const fields = settings.data.customFields.filter((f) => f.isActive && f.showInPrint && quote.customFields[f.id!])
  return (
    <PrintPage back={{ to: `/sales/quotes/${quote.id}`, label: 'Back to quote' }} companyIds={[quote.companyId]} title="Quote" footer={quote.quoteNo}
      stamp={quote.status === 1 ? 'Draft' : quote.status === 4 && 'Declined'}>
      <Meta rows={[
        ['Quote number', quote.quoteNo], ['Quote date', date(quote.quoteDate)], ['Valid until', quote.validUntil && date(quote.validUntil)], ['Your reference', quote.referenceNo],
        ['Place of supply', stateWithCode(quote.placeOfSupply)], ['Project', quote.projectCode],
        ...fields.map((f): [string, ReactNode] => [f.label, f.type === 3 ? date(quote.customFields[f.id!]) : quote.customFields[f.id!]]),
      ]} />
      <Parties document={quote} to="Quote for" />
      {quote.subject && <Block title="Subject"><p>{quote.subject}</p></Block>}
      <LinesAndTotals document={quote} total="Quote total" />
      {quote.remarks && <Block ruled title="Notes"><p>{quote.remarks}</p></Block>}
      {quote.terms && <Block ruled title="Terms"><p>{quote.terms}</p></Block>}
      <Signatures labels={['Accepted by (name, signature and stamp)']} companyId={quote.companyId} />
    </PrintPage>
  )
}

export function OrderPrintPage() {
  const query = usePrintDocument<CustomerOrder>('/customer-orders')
  const order = query.data
  if (!order) return <PageState error={query.isError && 'This order could not be loaded.'} />
  const direct = order.orderType === 3
  return (
    <PrintPage back={{ to: `/sales/orders/${order.id}`, label: 'Back to order' }} companyIds={[order.companyId]} title={direct ? 'Sales order' : 'Order acceptance'}
      footer={order.orderNo ?? 'Draft order'} stamp={order.status === 4 ? 'Cancelled' : !order.orderNo && 'Draft'}>
      <Meta rows={[
        ['Order number', order.orderNo ?? 'Draft'], ['Order date', date(order.orderDate)], [direct ? 'Your reference' : `${orderTypes[order.orderType]}`.replace('Customer\'s', 'Your'), order.customerReference],
        ['Expected delivery', order.expectedDelivery && date(order.expectedDelivery)], ['Quote', order.quote?.number], ['Valid from', order.validFrom && date(order.validFrom)],
        ['Valid to', order.validTo && date(order.validTo)], ['Place of supply', stateWithCode(order.placeOfSupply)], ['Project', order.projectCode],
        ['Approved value before tax', !direct && `₹${money(order.approvedValue)}`],
      ]} />
      <Parties document={order} to="Order from" />
      {order.lines.length > 0 && <LinesAndTotals document={order} total="Order total" />}
      {order.remarks && <Block ruled title="Notes"><p>{order.remarks}</p></Block>}
      {order.terms && <Block ruled title="Terms"><p>{order.terms}</p></Block>}
      <Signatures labels={['Accepted by the customer (name, signature and stamp)']} companyId={order.companyId} />
    </PrintPage>
  )
}

const copies = ['Original for consignee', 'Duplicate for transporter', 'Triplicate for consigner']

/** Printable delivery challan with the particulars and the three copies of CGST rule 55. */
export function ChallanPrintPage() {
  const query = usePrintDocument<Challan>('/delivery-challans')
  const [copy, setCopy] = useState(copies[0])
  const challan = query.data
  if (!challan) return <PageState error={query.isError && 'This challan could not be loaded.'} />
  return (
    <PrintPage back={{ to: `/sales/challans/${challan.id}`, label: 'Back to challan' }} companyIds={[challan.companyId]} title="Delivery challan" aside={challan.challanNo ? copy : undefined}
      footer={challan.challanNo ?? 'Draft challan'} stamp={challan.status === 5 ? 'Cancelled' : !challan.challanNo && 'Draft'}
      tools={<Select aria-label="Copy" className="w-60" value={copy} onChange={(e) => setCopy(e.target.value)}>{copies.map((c) => <option key={c}>{c}</option>)}</Select>}>
      <Meta rows={[
        ['Challan number', challan.challanNo ?? 'Draft'], ['Challan date', date(challan.challanDate)], ['Purpose', challanTypes[challan.challanType]], ['Order', challan.customerOrderNo],
        ['Your reference', challan.referenceNo], ['Place of supply', stateWithCode(challan.placeOfSupply)], ['Mode', challan.transportMode && transportModes[challan.transportMode]],
        ['Transporter', challan.transporterName], ['Vehicle number', challan.vehicleNo], ['Transport document', challan.transportDocNo], ['E-way bill', challan.ewayBill?.number], ['Project', challan.projectCode],
      ]} />
      <Parties document={challan} to="Consignee" />
      <LinesAndTotals document={challan} total="Value of goods" />
      {challan.remarks && <Block ruled title="Notes"><p>{challan.remarks}</p></Block>}
      {challan.terms && <Block ruled title="Terms"><p>{challan.terms}</p></Block>}
      <Signatures labels={['Received in good condition (name, signature and date)']} companyId={challan.companyId} />
    </PrintPage>
  )
}
