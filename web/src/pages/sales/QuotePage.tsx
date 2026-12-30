import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { useNavigate, useParams, useSearchParams } from 'react-router-dom'
import { api } from '../../lib/api'
import { useAccess } from '../../lib/access'
import { addDays, date, today } from '../../lib/format'
import { DocumentStatus } from '../../components/DocumentStatus'
import { Attachments } from '../../components/Attachments'
import { ActionMenu, Alert, Button, Card, DialogFooter, Field, Input, Modal, Notice, PageHeader, PageState, Select } from '../../components/ui'
import { SendQuoteDialog } from './SendQuoteDialog'
import { LinesCard, LinkedCard, NotesCard, PartyCard, SaveProblem, TotalsCard } from './SalesForm'
import { blankLine, copyLine, headerOf, linesBody, partyFields, useCompany, useSalesDocument } from './salesDocument'
import { useQuoteSettings } from './useQuoteSettings'
import { invoiceStatuses, orderStatuses, quoteStatuses, type CustomField, type Quote, type QuoteSettings, type SalesLine } from './salesTypes'

export function QuotePage() {
  const { id } = useParams()
  const [params] = useSearchParams()
  const copyOf = id ? null : params.get('copyOf')
  const quote = useQuery({ queryKey: ['/quotes', id ?? copyOf], queryFn: () => api<Quote>(`/quotes/${id ?? copyOf}`), enabled: !!(id ?? copyOf) })
  const settings = useQuoteSettings()
  if (((id ?? copyOf) && !quote.data) || !settings.data) return <PageState error={(quote.isError || settings.isError) && 'This quote could not be loaded.'} />
  return <Editor key={id ? quote.data!.rowVersion : `new-${copyOf}`} quote={id ? quote.data! : null} from={copyOf ? quote.data! : null} settings={settings.data} />
}

function CustomInput({ field: f, value, onChange, error }: { field: CustomField; value: string; onChange: (v: string) => void; error?: string[] }) {
  const choices = f.type === 4 ? ['Yes', 'No'] : f.choices
  return (
    <Field label={f.required ? `${f.label} (required)` : f.label} error={error}>
      {f.type === 4 || f.type === 5
        ? <Select value={value} onChange={(e) => onChange(e.target.value)}><option value="">–</option>{choices.map((c) => <option key={c}>{c}</option>)}</Select>
        : <Input type={f.type === 2 ? 'number' : f.type === 3 ? 'date' : 'text'} step="any" value={value} onChange={(e) => onChange(e.target.value)} />}
    </Field>
  )
}

function Editor({ quote, from, settings }: { quote: Quote | null; from: Quote | null; settings: QuoteSettings }) {
  const { can } = useAccess()
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const [params, setParams] = useSearchParams()
  const [declining, setDeclining] = useState(false)
  const [reason, setReason] = useState('')
  const start = quote ?? from
  const [header, setHeader] = useState(() => ({ ...headerOf(start), ...(start ? {} : { remarks: settings.preferences.remarks, terms: settings.preferences.terms }) }))
  const [own, setOwn] = useState(() => {
    const quoteDate = quote?.quoteDate ?? today()
    return { quoteDate, validUntil: quote ? quote.validUntil : addDays(quoteDate, settings.preferences.validityDays) as string | null, referenceNo: start?.referenceNo ?? null, subject: start?.subject ?? null }
  })
  const [custom, setCustom] = useState<Record<string, string>>(start?.customFields ?? {})
  const [lines, setLines] = useState<SalesLine[]>(() => quote?.lines ?? from?.lines.map((l) => copyLine(l)) ?? [blankLine()])

  const manage = can('sales.orders.manage', 'sales.invoices.manage')
  const status = quote?.status ?? 1
  const editable = manage && [1, 2, 7].includes(status)
  const open = [2, 3, 7].includes(status)
  const company = useCompany(header, !quote)
  const { save, remove, err, busy } = useSalesDocument<Quote>({
    path: '/quotes', home: '/sales/quotes', record: quote, editable,
    body: () => ({ ...header, ...own, companyId: company.companyId, branchId: company.branchId, customFields: custom, lines: linesBody(lines) }),
  })
  const sending = !!quote && params.get('send') === '1'
  const act = (action: string) => save.mutate({ action })
  const setDate = (quoteDate: string) => setOwn({ ...own, quoteDate, validUntil: !quote && quoteDate ? addDays(quoteDate, settings.preferences.validityDays) : own.validUntil })
  const fields = settings.customFields.filter((f) => f.isActive)

  return (
    <form onSubmit={(e) => { e.preventDefault(); save.mutate({}) }} className="space-y-6">
      <PageHeader sticky back={{ to: '/sales/quotes', label: 'Quotes' }} title={quote?.quoteNo ?? 'New quote'} status={quote && <DocumentStatus status={status} labels={quoteStatuses} />} actions={<>
        {editable && <Button type="submit" variant="secondary" disabled={busy}>{status === 1 ? 'Save draft' : 'Save changes'}</Button>}
        {quote && <Button type="button" variant="secondary" icon="print" onClick={() => navigate(`/sales/quotes/${quote.id}/print`)}>Print / PDF</Button>}
        {editable && status === 1 && <Button type="button" icon="mail" disabled={busy} onClick={() => save.mutate({ open: 'send=1' })}>Save and send</Button>}
        {manage && (status === 2 || status === 7) && <>
          <Button type="button" variant="secondary" disabled={busy} onClick={() => setDeclining(true)}>Declined</Button>
          <Button type="button" disabled={busy} onClick={() => act('accept')}>Mark as accepted</Button>
        </>}
        {status === 3 && can('sales.invoices.manage') && <Button type="button" variant={can('sales.orders.manage') ? 'secondary' : 'primary'} onClick={() => navigate(`/sales/invoices/new?quoteId=${quote!.id}`)}>Create invoice</Button>}
        {status === 3 && can('sales.orders.manage') && <Button type="button" onClick={() => navigate(`/sales/orders/new?quoteId=${quote!.id}`)}>Create sales order</Button>}
        {status === 4 && manage && <Button type="button" disabled={busy} onClick={() => act('reopen')}>Reopen</Button>}
        {quote && <ActionMenu items={[
          manage && status === 1 && { label: 'Mark as sent', onSelect: () => act('sent') },
          manage && (status === 2 || status === 7) && { label: 'E-mail again', onSelect: () => save.mutate({ open: 'send=1' }) },
          (status === 2 || status === 7) && can('sales.orders.manage') && { label: 'Create sales order', onSelect: () => navigate(`/sales/orders/new?quoteId=${quote.id}`) },
          (status === 2 || status === 7) && can('sales.invoices.manage') && { label: 'Create invoice', onSelect: () => navigate(`/sales/invoices/new?quoteId=${quote.id}`) },
          manage && status === 3 && { label: 'Back to sent', onSelect: () => act('reopen') },
          manage && status === 3 && { label: 'Mark as declined', onSelect: () => setDeclining(true) },
          manage && { label: 'Make a copy', onSelect: () => navigate(`/sales/quotes/new?copyOf=${quote.id}`) },
          manage && status === 1 && { label: 'Delete draft', danger: true, disabled: busy, onSelect: () => remove.mutate(undefined) },
        ]} />}
      </>} />

      <SaveProblem problem={save.problem ?? remove.problem} shown={[...partyFields, 'quoteDate', 'validUntil', 'referenceNo', 'subject', 'remarks']} />
      {status === 4 && <Notice tone="bad">Declined{quote?.declineReason ? `: ${quote.declineReason}` : ' by the customer.'}</Notice>}
      {status === 7 && <Notice tone="warn">This quote was valid until {date(quote?.validUntil)}. Change the date to offer it again.</Notice>}
      {open && quote?.emailedAt && <p className="text-sm text-muted">Last e-mailed on {date(quote.emailedAt)}.</p>}

      <div className="grid gap-6 xl:grid-cols-[minmax(0,1fr)_22rem] xl:items-start">
        <PartyCard header={header} onChange={setHeader} company={company} err={err} editable={editable}>
          <Field label="Quote date" error={err('quoteDate')}><Input type="date" required value={own.quoteDate} onChange={(e) => setDate(e.target.value)} /></Field>
          <Field label="Valid until" error={err('validUntil')}><Input type="date" value={own.validUntil ?? ''} onChange={(e) => setOwn({ ...own, validUntil: e.target.value || null })} /></Field>
          <Field label="Reference number" error={err('referenceNo')}><Input value={own.referenceNo ?? ''} onChange={(e) => setOwn({ ...own, referenceNo: e.target.value || null })} /></Field>
          <Field label="Subject" error={err('subject')}><Input value={own.subject ?? ''} onChange={(e) => setOwn({ ...own, subject: e.target.value || null })} /></Field>
        </PartyCard>
        <TotalsCard document={quote} label="Quote total" />
      </div>
      <LinesCard lines={lines} onChange={setLines} blank={() => blankLine()} editable={editable} errors={save.problem?.errors} />
      {fields.length > 0 && (
        <Card title="Other details">
          <fieldset disabled={!editable} className="grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
            {fields.map((f) => <CustomInput key={f.id} field={f} value={custom[f.id!] ?? ''} onChange={(v) => setCustom({ ...custom, [f.id!]: v })} error={err(`customFields.${f.id}`)} />)}
          </fieldset>
        </Card>
      )}
      <NotesCard header={header} onChange={setHeader} err={err} editable={editable} document="quote" />
      {quote && <LinkedCard groups={[{ label: 'Sales order', to: '/sales/orders', items: quote.orders, statuses: orderStatuses }, { label: 'Invoice', to: '/sales/invoices', items: quote.invoices, statuses: invoiceStatuses }]} />}
      {quote && <Attachments entityType="Quote" entityId={quote.id} canEdit={manage} />}

      {sending && <SendQuoteDialog quote={quote} onClose={() => { setParams({}, { replace: true }); void queryClient.invalidateQueries({ queryKey: ['/quotes'] }) }} />}
      <Modal title="Mark as declined" open={declining} onClose={() => setDeclining(false)}>
        <div className="space-y-4">
          <Field label="Reason (optional)" error={err('remarks')}><Input value={reason} onChange={(e) => setReason(e.target.value)} /></Field>
          {save.problem && !save.problem.errors && <Alert>{save.problem.title}</Alert>}
          <DialogFooter><Button type="button" disabled={busy} onClick={() => save.mutate({ action: 'decline', remarks: reason })}>Mark as declined</Button></DialogFooter>
        </div>
      </Modal>
    </form>
  )
}
