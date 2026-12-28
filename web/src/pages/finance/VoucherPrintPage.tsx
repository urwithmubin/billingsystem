import { useParams } from 'react-router-dom'
import { date, money } from '../../lib/format'
import { PageState } from '../../components/ui'
import { Block, Items, Meta, PrintPage, Signatures, Words } from '../../print/PrintSheet'
import { useFinance, voucherStatuses, voucherTypes, type Voucher } from './financeTypes'

export function VoucherPrintPage() {
  const { id } = useParams()
  const query = useFinance<Voucher>(`/vouchers/${id}`)
  const v = query.data
  if (!v) return <PageState error={query.isError && 'This voucher could not be loaded.'} />
  const credit = v.lines.reduce((s, l) => s + Math.round(l.credit * 100), 0) / 100
  return (
    <PrintPage back={{ to: `/finance/vouchers/${v.id}`, label: 'Back to voucher' }} companyIds={[v.companyId]} title={`${voucherTypes[v.voucherType].label} voucher`} footer={v.voucherNo ?? 'Draft voucher'}
      stamp={v.status === 3 ? 'Cancelled' : v.status === 1 && 'Draft'}>
      <Meta rows={[['Voucher number', v.voucherNo ?? 'Draft'], ['Voucher date', date(v.voucherDate)], ['Reference', v.reference], ['Status', voucherStatuses[v.status].label]]} />
      <Items rows={v.lines} total columns={[
        { header: 'No.', cell: (l) => l.lineNo, align: 'center' },
        { header: 'Account', cell: (l) => <>{[l.accountName, l.partyName].filter(Boolean).join(', ')}{l.narration && <small>{l.narration}</small>}</>, grow: true, total: 'Total' },
        { header: 'Code', cell: (l) => l.accountCode },
        { header: 'Project', cell: (l) => l.projectCode, optional: true },
        { header: 'Debit', cell: (l) => (l.debit ? money(l.debit) : ''), align: 'right', total: money(v.total) },
        { header: 'Credit', cell: (l) => (l.credit ? money(l.credit) : ''), align: 'right', total: money(credit) },
      ]} />
      <Words title="Amount in words" amount={v.total} />
      {v.narration && <Block title="Narration"><p>{v.narration}</p></Block>}
      {v.cancelReason && <Block title="Reason for cancellation"><p>{v.cancelReason}</p></Block>}
      <Signatures labels={['Prepared by', 'Checked by']} companyId={v.companyId} />
    </PrintPage>
  )
}
