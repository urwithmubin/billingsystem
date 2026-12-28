import type { ReactNode } from 'react'
import { usePrintDocument } from '../../lib/usePrintDocument'
import { date, money, qty } from '../../lib/format'
import { addressLines } from '../../lib/address'
import { PageState } from '../../components/ui'
import { Block, Items, Meta, PartyBlock, PrintPage, Signatures, Totals, Words, type PrintColumn } from '../../print/PrintSheet'
import type { StockDocument, StockLine, StoreAddress } from './storeTypes'

const Store = ({ title, store }: { title: string; store: StoreAddress | null }) => store && (
  <section className="party"><h3>{title}</h3><p className="name">{store.name} ({store.code})</p>{store.address && <p className="whitespace-pre-line">{store.address}</p>}</section>
)

const Project = ({ title, doc }: { title: string; doc: StockDocument }) => (
  <section className="party">
    <h3>{title}</h3>
    <p className="name">{doc.projectName} ({doc.projectCode})</p>
    {doc.projectCustomer && <><p>{doc.projectCustomer.name}</p>{addressLines(doc.projectCustomer.address).map((l) => <p key={l}>{l}</p>)}</>}
  </section>
)

/** Title, number label, the two sides and who signs, for each kind of store document. */
const layouts: Record<number, { title: string; number: string; sides: (d: StockDocument) => ReactNode; sign: string[] }> = {
  1: { title: 'Opening stock', number: 'Document number', sides: (d) => <Store title="Store" store={d.store} />, sign: ['Prepared by'] },
  2: {
    title: 'Material receipt (GRN)', number: 'GRN number', sign: ['Delivered by', 'Checked by store'],
    sides: (d) => <>{d.vendor && <PartyBlock title="Received from vendor" party={d.vendor} />}<Store title="Received at store" store={d.store} /></>,
  },
  3: { title: 'Material issue to project', number: 'Issue number', sides: (d) => <><Store title="Issued from store" store={d.store} /><Project title="Issued to project" doc={d} /></>, sign: ['Issued by store', 'Received at site'] },
  4: { title: 'Store transfer', number: 'Transfer number', sides: (d) => <><Store title="From store" store={d.store} /><Store title="To store" store={d.toStore ?? d.store} /></>, sign: ['Issued by', 'Received by'] },
  5: { title: 'Return to vendor', number: 'Return number', sides: (d) => <><Store title="Returned from store" store={d.store} />{d.vendor && <PartyBlock title="Returned to vendor" party={d.vendor} />}</>, sign: ['Issued by store', 'Received by vendor'] },
  6: { title: 'Material return from project', number: 'Return number', sides: (d) => <><Project title="Returned from project" doc={d} /><Store title="Received at store" store={d.store} /></>, sign: ['Returned by', 'Checked by store'] },
  7: { title: 'Stock adjustment', number: 'Adjustment number', sides: (d) => <Store title="Store" store={d.store} />, sign: ['Prepared by'] },
  8: { title: 'Physical stock count', number: 'Count number', sides: (d) => <Store title="Store" store={d.store} />, sign: ['Counted by', 'Checked by'] },
}

export function StockDocumentPrintPage() {
  const query = usePrintDocument<StockDocument>('/stock-documents')
  const doc = query.data
  if (!doc) return <PageState error={query.isError && 'This transaction could not be loaded.'} />
  const type = doc.documentType
  const layout = layouts[type]
  const cancelled = doc.status === 5
  // Costs are entered on receipts and opening stock; other documents only move quantities.
  const valued = (type === 1 || type === 2) && doc.lines.every((l) => l.unitCost != null)
  const value = (l: StockLine) => (l.quantity ?? 0) * (l.unitCost ?? 0)
  const total = Math.round(doc.lines.reduce((s, l) => s + value(l), 0) * 100) / 100

  const columns: PrintColumn<StockLine>[] = [
    { header: 'No.', cell: (_, i) => i + 1, align: 'center' },
    { header: 'Material', cell: (l) => <>{l.materialName}<small>{l.materialCode}{l.remarks ? `, ${l.remarks}` : ''}</small></>, grow: true, total: 'Total' },
    { header: 'Brand', cell: (l) => l.brandName, optional: true },
    { header: type === 4 ? 'From location' : 'Location', cell: (l) => l.locationCode, optional: true },
    ...(type === 4 ? [{ header: 'To location', cell: (l: StockLine) => l.toLocationCode, optional: true }] : []),
    { header: 'Batch', cell: (l) => l.batchNo, optional: true },
    { header: type === 8 ? 'Counted' : type === 7 ? 'Added or removed' : 'Quantity', cell: (l) => `${type === 7 && (l.quantity ?? 0) > 0 ? '+' : ''}${qty(l.quantity)} ${l.uomCode ?? ''}`, align: 'right' },
    ...(valued ? [
      { header: 'Unit cost', cell: (l: StockLine) => money(l.unitCost), align: 'right' as const },
      { header: 'Value', cell: (l: StockLine) => money(value(l)), align: 'right' as const, total: money(total) },
    ] : []),
  ]

  return (
    <PrintPage back={{ to: `/store/documents/${doc.id}`, label: 'Back to transaction' }} companyIds={[doc.companyId]} title={cancelled ? `Cancelled: ${layout.title.toLowerCase().replace('(grn)', '(GRN)')}` : layout.title}
      footer={doc.documentNo ?? 'Draft'} stamp={cancelled ? 'Cancelled' : doc.status < 4 && 'Not posted'}>
      <Meta rows={[
        [layout.number, doc.documentNo ?? 'Draft'], ['Date', date(doc.documentDate)], [type === 2 ? 'Vendor bill / challan' : 'Reference', doc.referenceNo],
        ['Project', type !== 3 && type !== 6 && doc.projectCode], ['Approved on', doc.approvedAt && date(doc.approvedAt)],
      ]} />
      <div className="parties">{layout.sides(doc)}</div>
      <Items rows={doc.lines} columns={columns} total={valued} />
      {valued ? (
        <div className="after keep">
          <div><Words title="Value in words" amount={total} />{doc.remarks && <Block title="Remarks"><p>{doc.remarks}</p></Block>}</div>
          <Totals rows={[['Number of items', String(doc.lines.length)], ['Total value', `₹${money(total)}`, 'grand']]} />
        </div>
      ) : doc.remarks && <Block ruled title="Remarks"><p>{doc.remarks}</p></Block>}
      <Signatures labels={layout.sign} companyId={doc.companyId} />
    </PrintPage>
  )
}
