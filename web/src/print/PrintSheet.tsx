import { useQuery } from '@tanstack/react-query'
import type { ReactNode } from 'react'
import { api } from '../lib/api'
import type { Address } from '../lib/types'
import { addressLines, stateWithCode } from '../lib/address'
import { useCompanyLogo } from '../lib/companyLogo'
import { date, money, today } from '../lib/format'
import { rupeesInWords } from '../lib/words'
import { Button, PageHeader, PageState } from '../components/ui'

export type Letterhead = {
  companyId: string; legalName: string; hasLogo: boolean; active: boolean; address: Address
  taxRegistrationNo: string | null; pan: string | null; phone: string | null; email: string | null
}

/** A customer or vendor as the API sends it with a document. */
export type Party = {
  code: string; name: string; address: Address; shippingAddress: Address | null; taxRegistrationNo: string | null; pan: string | null
  contactName: string | null; phone: string | null; email: string | null
}

export type PrintBankAccount = { id: string; bankName: string; branchName: string | null; accountName: string; accountNo: string; ifsc: string | null }

const useLetterheads = () => useQuery({ queryKey: ['companies', 'letterheads'], queryFn: () => api<Letterhead[]>('/companies/letterheads'), staleTime: 5 * 60_000 })

type Row = [label: string, value: ReactNode]

/** Label and value rows; empty values are left out. */
export function KeyValues({ rows, className = '' }: { rows: Row[]; className?: string }) {
  return <dl className={`kv ${className}`}>{rows.filter(([, v]) => v).map(([k, v]) => <div key={k}><dt>{k}</dt><dd>{v}</dd></div>)}</dl>
}

function CompanyHead({ company }: { company: Letterhead }) {
  const logo = useCompanyLogo(company.hasLogo ? company.companyId : undefined).data
  return (
    <header className={`lh ${logo ? '' : 'lh-plain'}`}>
      {logo && <div className="logo"><img src={logo} alt="" /></div>}
      <div className="co">
        <h1>{company.legalName}</h1>
        {addressLines(company.address).map((l) => <p key={l}>{l}</p>)}
        <p>{[company.phone, company.email].filter(Boolean).join(', ')}</p>
      </div>
      <KeyValues className="ids" rows={[['GSTIN', company.taxRegistrationNo], ['PAN', company.pan], ['State', stateWithCode(company.address.state)]]} />
    </header>
  )
}

function CompanyName({ company }: { company: Letterhead }) {
  const logo = useCompanyLogo(company.hasLogo ? company.companyId : undefined).data
  return <div>{logo && <img src={logo} alt="" />}<span>{company.legalName}</span></div>
}

/** Full letterhead for one company; the logos and names in a row when a report covers several. */
function Companies({ list }: { list: Letterhead[] }) {
  if (list.length === 1) return <CompanyHead company={list[0]} />
  return <div className="lh-many">{list.map((c) => <CompanyName key={c.companyId} company={c} />)}</div>
}

const Band = ({ title, aside }: { title: string; aside?: string }) => <div className="band"><h2>{title}</h2>{aside && <span>{aside}</span>}</div>

/** Paper size, margins and the line under the border: what this is on the left, the page number on the right. */
function PageSetup({ footer, landscape }: { footer: string; landscape?: boolean }) {
  const text = footer.replace(/[\\"]/g, '\\$&').replace(/\s+/g, ' ')
  const box = 'font: 7.5pt "Inter Variable", sans-serif; vertical-align: top; padding-top: 2mm;'
  return <style>{`@page { size: A4 ${landscape ? 'landscape' : 'portrait'}; margin: 8mm 9mm 11mm; @bottom-left { content: "${text}"; ${box} } @bottom-right { content: "Page " counter(page) " of " counter(pages); ${box} } }`}</style>
}

/** Top of a printed report; hidden on screen. The report's own table follows it and is restyled by print.css. */
export function ReportPrintHead({ title, period, scope }: { title: string; period?: string; scope?: string }) {
  const companies = useLetterheads().data?.filter((c) => c.active) ?? []
  return (
    <div className="print-head print-report hidden print:block">
      <PageSetup landscape footer={`${companies.length === 1 ? `${companies[0].legalName}. ` : ''}Printed on ${date(today())}`} />
      <div className="print-frame" />
      <Companies list={companies} />
      <Band title={title} aside={period} />
      {scope && <p className="scope">{scope}</p>}
    </div>
  )
}

type SheetProps = {
  /** The companies the document is from; normally one. */
  companyIds: string[]
  title: string
  /** Small text at the right of the title, such as "Original for recipient". */
  aside?: string
  /** Under the page border, after the company's name. */
  footer: string
  /** Printed large across the page: Draft, Cancelled. */
  stamp?: string | false
  children: ReactNode
}

/** One document with its border, letterhead and title. */
export function PrintSheet({ companyIds, title, aside, footer, stamp, children }: SheetProps) {
  const all = useLetterheads().data ?? []
  const own = all.filter((c) => companyIds.includes(c.companyId))
  const companies = own.length ? own : all.filter((c) => c.active)
  return (
    <article className="print-doc print-head">
      <PageSetup footer={[companies.length === 1 && companies[0].legalName, footer].filter(Boolean).join(', ')} />
      <div className="print-frame" />
      {stamp && <div className="void" aria-hidden><span>{stamp}</span></div>}
      <Companies list={companies} />
      <Band title={title} aside={aside} />
      {children}
    </article>
  )
}

/** The print preview page of a document: a toolbar on screen, and the sheet. The browser's "Save as PDF" makes the PDF. */
export function PrintPage({ back, tools, ...sheet }: SheetProps & { back: { to: string; label: string }; tools?: ReactNode }) {
  const letterheads = useLetterheads()
  const company = letterheads.data?.find((c) => c.companyId === sheet.companyIds[0])
  const logo = useCompanyLogo(company?.hasLogo ? company.companyId : undefined)
  if (!letterheads.data) return <PageState error={letterheads.isError && 'The company details could not be loaded.'} />
  return (
    <div className="space-y-6">
      <div className="print:hidden">
        <PageHeader sticky back={back} title="Print preview" actions={<>{tools}<Button icon="print" disabled={logo.isLoading} onClick={() => window.print()}>Print or save as PDF</Button></>} />
      </div>
      <div className="overflow-x-auto print:overflow-visible" tabIndex={0} role="region" aria-label={`${sheet.title} preview`}>
        <div className="print-paper"><PrintSheet {...sheet} /></div>
      </div>
    </div>
  )
}

/** Number, dates and references in a ruled grid under the title. */
export function Meta({ rows }: { rows: Row[] }) {
  const shown = rows.filter(([, v]) => v)
  const cols = shown.length <= 4 ? shown.length : shown.length === 5 || shown.length === 6 || shown.length === 9 ? 3 : 4
  // Fill the last row, so that the grid has no hole.
  const blanks = (cols - (shown.length % cols)) % cols
  return (
    <dl className="meta" style={{ '--cols': cols } as React.CSSProperties}>
      {shown.map(([k, v], i) => <div key={k} className={i % cols === 0 ? 'first' : ''}><dt>{k}</dt><dd>{v}</dd></div>)}
      {Array.from({ length: blanks }, (_, i) => <div key={i} aria-hidden />)}
    </dl>
  )
}

export function PartyBlock({ title, party, address = party.address, brief }: { title: string; party: Party; address?: Address; brief?: boolean }) {
  const short: Row[] = [['GSTIN', party.taxRegistrationNo], [brief ? 'State' : 'PAN', brief ? stateWithCode(address.state) : party.pan],
    ...(brief ? [] : [['State', stateWithCode(address.state)], ['Phone', party.phone]] as Row[])]
  const wide: Row[] = brief ? [] : [['Contact', party.contactName], ['E-mail', party.email]]
  return (
    <section className="party">
      <h3>{title}</h3>
      <p className="name">{party.name}</p>
      {addressLines(address).map((l) => <p key={l}>{l}</p>)}
      <dl className="kv ids-2">
        {short.filter(([, v]) => v).map(([k, v]) => <div key={k}><dt>{k}</dt><dd>{v}</dd></div>)}
        {wide.filter(([, v]) => v).map(([k, v]) => <div key={k} className="wide"><dt>{k}</dt><dd>{v}</dd></div>)}
      </dl>
    </section>
  )
}

export function AmountBlock({ title, amount }: { title: string; amount: number }) {
  return <section className="party amount"><h3>{title}</h3><p className="big">₹{money(amount)}</p><p>{rupeesInWords(amount)}</p></section>
}

export type PrintColumn<T> = {
  header: ReactNode
  cell: (row: T, index: number) => ReactNode
  align?: 'right' | 'center'
  /** Takes the space the other columns leave, and wraps. One per table. */
  grow?: boolean
  /** Left out when every row is blank. */
  optional?: boolean
  /** Shown in the total row. */
  total?: ReactNode
}

export function Items<T>({ rows, columns: all, dense, total }: { rows: T[]; columns: PrintColumn<T>[]; dense?: boolean; total?: boolean }) {
  const columns = all.filter((c) => !c.optional || rows.some((r, n) => c.cell(r, n)))
  const look = (c: PrintColumn<T>) => `${c.align ?? ''} ${c.grow ? 'grow-cell' : 'tight'}`
  return (
    <table className={`items ${dense ? 'dense' : ''}`}>
      <thead><tr>{columns.map((c, i) => <th key={i} scope="col" className={c.align} style={c.grow ? { width: '100%' } : undefined}>{c.header}</th>)}</tr></thead>
      <tbody>
        {rows.map((r, n) => <tr key={n}>{columns.map((c, i) => <td key={i} className={look(c)}>{c.cell(r, n)}</td>)}</tr>)}
        {total && <tr className="sum">{columns.map((c, i) => <td key={i} className={look(c)}>{c.total}</td>)}</tr>}
      </tbody>
    </table>
  )
}

export type TotalLine = [label: string, value: string, look?: 'mid' | 'grand']

export function Totals({ rows }: { rows: (TotalLine | false)[] }) {
  return <dl className="totals">{rows.filter((r) => r !== false).map(([k, v, look]) => <div key={k} className={look}><dt>{k}</dt><dd>{v}</dd></div>)}</dl>
}

export function Block({ title, children, ruled }: { title?: string; children: ReactNode; ruled?: boolean }) {
  return <section className={`block keep ${ruled ? 'ruled' : ''}`}>{title && <h3>{title}</h3>}{children}</section>
}

export const Words = ({ title, amount }: { title: string; amount: number }) => <Block title={title}><p><b>{rupeesInWords(amount)}</b></p></Block>

export function Banks({ accounts }: { accounts: PrintBankAccount[] | null | undefined }) {
  if (!accounts?.length) return null
  return (
    <Block ruled title={accounts.length === 1 ? 'Bank details for payment' : 'Bank details for payment (use any one account)'}>
      <div className="banks">
        {accounts.map((b) => <KeyValues key={b.id} rows={[['Bank', [b.bankName, b.branchName].filter(Boolean).join(', ')], ['Account name', b.accountName], ['Account number', b.accountNo], ['IFSC', b.ifsc]]} />)}
      </div>
    </Block>
  )
}

/** Signature boxes at the foot of the page; the last one is for the company. */
export function Signatures({ labels, companyId }: { labels: string[]; companyId?: string }) {
  const company = useLetterheads().data?.find((c) => c.companyId === companyId)
  return (
    <>
      <div className="push" />
      <footer className="signs">
        {labels.map((l) => <div key={l}><span /><p className="rule">{l}</p></div>)}
        <div><p>{company && <>For <b>{company.legalName}</b></>}</p><p className="rule">Authorised signatory</p></div>
      </footer>
    </>
  )
}
