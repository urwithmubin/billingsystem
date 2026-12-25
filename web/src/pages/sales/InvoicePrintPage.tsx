import { useQuery } from '@tanstack/react-query'
import { useParams } from 'react-router-dom'
import { api } from '../../lib/api'
import { date, money, qty } from '../../lib/format'
import { rupeesInWords } from '../../lib/words'
import { useCompanyLogo } from '../../lib/companyLogo'
import { Button, PageHeader, PageState } from '../../components/ui'
import type { Invoice } from './salesTypes'

/** Printable tax invoice; the browser's "Save as PDF" produces the PDF. */
export function InvoicePrintPage() {
  const { id } = useParams()
  const invoice = useQuery({ queryKey: ['/invoices', id], queryFn: () => api<Invoice>(`/invoices/${id}`) }).data
  const logo = useCompanyLogo(invoice?.companyId)
  if (!invoice) return <PageState />
  const accounts = invoice.status === 7 ? [] : invoice.bankAccounts ?? []
  const additions = invoice.taxLines.filter((t) => t.kind === 1)
  const taxCodes = [...new Set(additions.map((t) => t.code))]
  const a = invoice.billingAddress

  return (
    <div className="space-y-6">
      <div className="print:hidden">
        <PageHeader sticky back={{ to: `/sales/invoices/${invoice.id}`, label: 'Back to invoice' }} title="Print preview" actions={<Button icon="print" disabled={logo.isLoading} onClick={() => window.print()}>Print or save as PDF</Button>} />
      </div>
      <article className="mx-auto max-w-4xl overflow-x-auto [&>*]:min-w-[40rem] print:[&>*]:min-w-0 rounded-card border border-rule bg-surface p-6 text-sm text-ink shadow-card sm:p-10 print:max-w-none print:p-0 print:shadow-none print:overflow-visible print:rounded-none print:border-0">
        <header className="flex justify-between gap-6 border-b border-rule-strong pb-4">
          <div>
            {logo.data && <img src={logo.data} alt="" className="mb-3 max-h-16 max-w-56 object-contain object-left" />}
            <h1 className="text-2xl font-semibold tracking-tight">{invoice.companyName}</h1>
            {invoice.companyTaxNo && <p>GSTIN: {invoice.companyTaxNo}</p>}
          </div>
          <div className="text-right">
            <h2 className="text-lg font-semibold">{invoice.status === 7 ? 'Cancelled invoice' : 'Tax invoice'}</h2>
            <p className="font-medium">{invoice.invoiceNo ?? 'DRAFT'}</p>
            <p>Date: {date(invoice.invoiceDate)}</p>
            <p>Due: {date(invoice.dueDate)}</p>
          </div>
        </header>
        <section className="grid grid-cols-2 gap-6 border-b border-rule-strong py-4">
          <div>
            <p className="text-xs text-muted">Bill to</p>
            <p className="font-semibold">{invoice.customerName}</p>
            <p>{[a.line1, a.line2].filter(Boolean).join(', ')}</p>
            <p>{[a.city, a.state, a.postalCode].filter(Boolean).join(', ')}</p>
            {invoice.customerTaxNo && <p>GSTIN: {invoice.customerTaxNo}</p>}
          </div>
          <div className="text-right">
            <p>Place of supply: {invoice.placeOfSupply ?? '–'}</p>
            {invoice.customerReference && <p>Your PO/WO: {invoice.customerReference}</p>}
            {invoice.projectCode && <p>Project: {invoice.projectCode}</p>}
          </div>
        </section>
        <table className="mt-4 w-full border-collapse [&_td]:tabular-nums">
          <thead>
            <tr className="border-b border-ink-2 text-left text-xs text-ink-2 [&_th]:font-medium">
              <th className="py-2 pr-2">#</th><th className="py-2 pr-2">Description</th><th className="py-2 pr-2">HSN/SAC</th>
              <th className="py-2 pr-2 text-right">Qty</th><th className="py-2 pr-2 text-right">Rate</th><th className="py-2 pr-2 text-right">Disc.</th>
              <th className="py-2 pr-2 text-right">Taxable</th>
              {taxCodes.map((c) => <th key={c} className="py-2 pr-2 text-right">{c}</th>)}
              <th className="py-2 text-right">Amount</th>
            </tr>
          </thead>
          <tbody>
            {invoice.lines.map((l) => (
              <tr key={l.lineNo} className="border-b border-rule align-top">
                <td className="py-2 pr-2">{l.lineNo}</td>
                <td className="py-2 pr-2">{l.description}</td>
                <td className="py-2 pr-2">{l.hsnSac ?? ''}</td>
                <td className="py-2 pr-2 text-right whitespace-nowrap">{qty(l.quantity)} {l.uomCode ?? ''}</td>
                <td className="py-2 pr-2 text-right">{money(l.rate)}</td>
                <td className="py-2 pr-2 text-right">{l.discountAmount ? money(l.discountAmount) : ''}</td>
                <td className="py-2 pr-2 text-right">{money(l.taxableAmount)}</td>
                {taxCodes.map((c) => {
                  const t = additions.find((x) => x.lineNo === l.lineNo && x.code === c)
                  return <td key={c} className="py-2 pr-2 text-right whitespace-nowrap">{t ? `${money(t.amount)}` : ''}{t && <span className="block text-xs text-muted">@{t.rate}%</span>}</td>
                })}
                <td className="py-2 text-right">{money(l.lineTotal)}</td>
              </tr>
            ))}
          </tbody>
        </table>
        <section className="mt-4 flex justify-between gap-8">
          <div className="max-w-sm space-y-2">
            <p><span className="text-muted">Amount in words:</span> {rupeesInWords(invoice.grossTotal)}</p>
            {invoice.terms && <div><p className="text-xs text-muted">Terms</p><p className="whitespace-pre-line">{invoice.terms}</p></div>}
          </div>
          <dl className="w-72 space-y-1 tabular-nums">
            <div className="flex justify-between"><dt>Taxable value</dt><dd>{money(invoice.taxableTotal)}</dd></div>
            {taxCodes.map((c) => <div key={c} className="flex justify-between"><dt>{c}</dt><dd>{money(additions.filter((t) => t.code === c).reduce((s, t) => s + t.amount, 0))}</dd></div>)}
            <div className="flex justify-between border-t border-ink-2 pt-1 font-semibold"><dt>Invoice total</dt><dd>₹{money(invoice.grossTotal)}</dd></div>
            {invoice.taxLines.filter((t) => t.kind === 2).map((t) => <div key={t.code} className="flex justify-between text-ink-2"><dt>Less {t.code} @{t.rate}%</dt><dd>{money(t.amount)}</dd></div>)}
            {invoice.deductionTotal > 0 && <div className="flex justify-between font-semibold"><dt>Net payable</dt><dd>₹{money(invoice.netTotal)}</dd></div>}
          </dl>
        </section>
        {accounts.length > 0 && (
          <section className="mt-6 break-inside-avoid border-t border-rule-strong pt-4">
            <h3 className="font-semibold">{accounts.length === 1 ? 'Bank details for payment' : 'Bank details for payment (use any one account)'}</h3>
            <div className="mt-2 grid grid-cols-2 gap-x-8 gap-y-4">
              {accounts.map((b) => (
                <dl key={b.id} className="grid break-inside-avoid grid-cols-[auto_minmax(0,1fr)] content-start gap-x-3 gap-y-0.5 [&_dd]:break-words [&_dt]:text-muted">
                  <dt>Bank</dt><dd>{[b.bankName, b.branchName].filter(Boolean).join(', ')}</dd>
                  <dt>Account name</dt><dd>{b.accountName}</dd>
                  <dt>Account number</dt><dd className="font-medium tabular-nums">{b.accountNo}</dd>
                  {b.ifsc && <><dt>IFSC</dt><dd>{b.ifsc}</dd></>}
                </dl>
              ))}
            </div>
          </section>
        )}
        <footer className="mt-12 flex justify-end">
          <div className="text-center"><div className="h-12" /><p className="border-t border-ink-2 px-8 pt-1">Authorised signatory</p></div>
        </footer>
      </article>
    </div>
  )
}
