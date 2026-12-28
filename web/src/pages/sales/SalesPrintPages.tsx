import { usePrintDocument } from '../../lib/usePrintDocument'
import { date, money, qty } from '../../lib/format'
import { stateWithCode } from '../../lib/address'
import { taxColumns, taxTotals } from '../../lib/taxLines'
import { PageState } from '../../components/ui'
import { AmountBlock, Block, Items, Meta, PartyBlock, PrintPage, Signatures, Totals, Words, type PrintColumn } from '../../print/PrintSheet'
import { paymentModes, type CreditNote, type Receipt } from './salesTypes'

/** Printable credit note, naming the invoice it corrects (CGST rule 53). */
export function CreditNotePrintPage() {
  const query = usePrintDocument<CreditNote>('/credit-notes')
  const note = query.data
  if (!note) return <PageState error={query.isError && 'This credit note could not be loaded.'} />
  const cancelled = note.status === 3
  const taxes = taxColumns(note.taxLines)
  const deductions = taxTotals(note.taxLines, 2)

  const columns: PrintColumn<CreditNote['lines'][number]>[] = [
    { header: 'No.', cell: (l) => l.lineNo, align: 'center' },
    { header: 'Description', cell: (l) => l.description, grow: true, total: 'Total' },
    { header: 'HSN/SAC', cell: (l) => l.hsnSac, optional: true },
    { header: 'Quantity', cell: (l) => (l.quantity ? `${qty(l.quantity)} ${l.uomCode ?? ''}` : ''), optional: true, align: 'right' },
    { header: 'Taxable', cell: (l) => money(l.taxableAmount), align: 'right', total: money(note.taxableTotal) },
    ...taxes.map((t): PrintColumn<CreditNote['lines'][number]> => ({
      header: <>{t.name}{t.rate != null && <small>{t.rate}%</small>}</>,
      cell: (l) => <>{t.lineRate(l.lineNo) != null && money(t.amount([l.lineNo]))}{t.rate == null && t.lineRate(l.lineNo) != null && <small>{t.lineRate(l.lineNo)}%</small>}</>,
      align: 'right', total: money(t.total),
    })),
    { header: 'Amount', cell: (l) => money(l.lineTotal), align: 'right', total: money(note.grossTotal) },
  ]

  return (
    <PrintPage back={{ to: `/sales/credit-notes/${note.id}`, label: 'Back to credit note' }} companyIds={[note.companyId]}
      title={cancelled ? 'Cancelled credit note' : 'Credit note'} aside={note.creditNoteNo ? 'Original for recipient' : undefined}
      footer={note.creditNoteNo ?? 'Draft credit note'} stamp={cancelled ? 'Cancelled' : !note.creditNoteNo && 'Draft'}>
      <Meta rows={[
        ['Credit note number', note.creditNoteNo ?? 'Draft'], ['Credit note date', date(note.creditNoteDate)], ['Against invoice', note.invoiceNo],
        ['Invoice date', date(note.invoiceDate)], ['Place of supply', stateWithCode(note.placeOfSupply)], ['Project', note.projectCode],
      ]} />
      <div className="parties">
        {note.customer && <PartyBlock title="Credit to" party={note.customer} />}
        <section className="party">
          <h3>Reason for credit</h3><p>{note.reason}</p>
          {cancelled && note.cancelReason && <><h3 className="mt-2">Reason for cancellation</h3><p>{note.cancelReason}</p></>}
        </section>
      </div>
      <Items rows={note.lines} columns={columns} dense={note.grossTotal >= 1e7} total />
      <div className="after keep">
        <Words title="Credit total in words" amount={note.grossTotal} />
        <Totals rows={[
          ['Taxable value', money(note.taxableTotal)],
          ...taxTotals(note.taxLines, 1).map((t): [string, string] => [t.label, money(t.amount)]),
          ['Credit note total', `₹${money(note.grossTotal)}`, deductions.length ? 'mid' : 'grand'],
          ...deductions.map((t): [string, string] => [t.label, money(t.amount)]),
          deductions.length > 0 && ['Net credit', `₹${money(note.netTotal)}`, 'grand'],
        ]} />
      </div>
      <Signatures labels={['Received by (name, signature and stamp)']} companyId={note.companyId} />
    </PrintPage>
  )
}

export function ReceiptPrintPage() {
  const query = usePrintDocument<Receipt>('/receipts')
  const receipt = query.data
  if (!receipt) return <PageState error={query.isError && 'This receipt could not be loaded.'} />
  const cancelled = receipt.status === 2
  const settled = receipt.allocations.filter((a) => !a.isReversed)
  return (
    <PrintPage back={{ to: `/sales/receipts/${receipt.id}`, label: 'Back to receipt' }} companyIds={[receipt.companyId]}
      title={cancelled ? 'Cancelled receipt' : 'Receipt'} footer={receipt.receiptNo} stamp={cancelled && 'Cancelled'}>
      <Meta rows={[
        ['Receipt number', receipt.receiptNo], ['Receipt date', date(receipt.receiptDate)], ['Payment mode', paymentModes[receipt.mode]],
        [receipt.mode === 3 ? 'Cheque number' : 'Transaction number', receipt.instrumentNo], [receipt.mode === 3 ? 'Cheque date' : 'Transaction date', receipt.instrumentDate && date(receipt.instrumentDate)],
        ['Bank', receipt.bankName],
      ]} />
      <div className="parties">
        {receipt.customer && <PartyBlock title="Received from" party={receipt.customer} />}
        <AmountBlock title="Amount received" amount={receipt.amount} />
      </div>
      {settled.length > 0 && (
        <Items rows={settled} total columns={[
          { header: 'No.', cell: (_, i) => i + 1, align: 'center' },
          { header: 'Invoice settled', cell: (a) => a.invoiceNo, grow: true, total: 'Total allocated' },
          { header: 'Allocated on', cell: (a) => date(a.allocatedOn) },
          { header: 'Amount', cell: (a) => money(a.amount), align: 'right', total: money(receipt.allocatedAmount) },
        ]} />
      )}
      {cancelled ? <Block ruled title="Reason for cancellation"><p>{receipt.cancelReason}</p></Block> : (
        <div className="after keep">
          <div>{receipt.remarks && <Block title="Remarks"><p>{receipt.remarks}</p></Block>}</div>
          <Totals rows={[['Allocated to invoices', money(receipt.allocatedAmount)], ['Held as advance', money(receipt.unallocated)], ['Amount received', `₹${money(receipt.amount)}`, 'grand']]} />
        </div>
      )}
      <Signatures labels={['Received by']} companyId={receipt.companyId} />
    </PrintPage>
  )
}
