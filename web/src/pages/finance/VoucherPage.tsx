import { useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { useLocation, useNavigate, useParams, useSearchParams } from 'react-router-dom'
import { ApiError, api, json, type Problem } from '../../lib/api'
import { useAccess } from '../../lib/access'
import { useList } from '../../lib/options'
import { useSave } from '../../lib/useSave'
import { date, money, today } from '../../lib/format'
import { Attachments } from '../../components/Attachments'
import { DocumentStatus } from '../../components/DocumentStatus'
import { MoneyRow } from '../../components/MoneyRow'
import { ActionMenu, Alert, Button, Card, DialogFooter, Field, IconButton, Input, Modal, PageHeader, PageState, Select, Textarea, cx, fieldErrors } from '../../components/ui'
import { AccountOptions } from './FinanceParts'
import { partyKinds, problemOf, useChart, useFinance, voucherStatuses, voucherTypes, type ChartOfAccounts, type PartyKind, type PartyOption, type Voucher, type VoucherType } from './financeTypes'

export function VoucherPage() {
  const { id } = useParams()
  const [params] = useSearchParams()
  const from = id ?? params.get('copy')
  const chart = useChart()
  const voucher = useFinance<Voucher>(`/vouchers/${from}`, !!from)
  if (!chart.data || (from && !voucher.data)) return <PageState error={(chart.isError && problemOf(chart.error)) || (voucher.isError && 'This voucher could not be loaded.')} />
  const type = Number(params.get('type'))
  return <Editor key={id ? voucher.data!.rowVersion : `new ${from}`} voucher={id ? voucher.data! : null} copy={id ? null : voucher.data ?? null} chart={chart.data} type={(type in voucherTypes ? type : 1) as VoucherType} />
}

type Line = { key: number; accountId: string; partyId: string; projectId: string; debit: string; credit: string; narration: string }
let lineKey = 0
const line = (debit = '', credit = ''): Line => ({ key: ++lineKey, accountId: '', partyId: '', projectId: '', debit, credit, narration: '' })
const paise = (v: string) => Math.round(Number(v || 0) * 100)

function Editor({ voucher, copy, chart, type }: { voucher: Voucher | null; copy: Voucher | null; chart: ChartOfAccounts; type: VoucherType }) {
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  /** Why posting was refused, carried over to the saved draft. */
  const refused = (useLocation().state as { refused?: Problem } | null)?.refused
  const { can } = useAccess()
  const companies = useList('/companies')
  const projects = useList('/projects')
  const source = voucher ?? copy
  const [header, setHeader] = useState({
    voucherType: source?.voucherType ?? type, voucherDate: voucher?.voucherDate ?? today(), companyId: source?.companyId ?? '', reference: source?.reference ?? '', narration: source?.narration ?? '',
  })
  const [lines, setLines] = useState<Line[]>(() => source
    ? source.lines.map((l) => ({ key: ++lineKey, accountId: l.accountId, partyId: l.partyId ?? '', projectId: l.projectId ?? '', debit: l.debit ? String(l.debit) : '', credit: l.credit ? String(l.credit) : '', narration: l.narration ?? '' }))
    : [line(), line()])
  const [cancelling, setCancelling] = useState(false)
  const [reason, setReason] = useState('')

  const status = voucher?.status ?? 1
  const editable = status === 1 && can('finance.vouchers.manage')
  const companyId = header.companyId || (companies.length === 1 ? companies[0].id : '')
  const own = projects.filter((p) => p.companyId === companyId)
  const [debit, credit] = [lines.reduce((s, l) => s + paise(l.debit), 0), lines.reduce((s, l) => s + paise(l.credit), 0)]
  const difference = debit - credit
  const setLine = (i: number, patch: Partial<Line>) => setLines(lines.map((l, j) => (j === i ? { ...l, ...patch } : l)))
  const account = (id: string) => chart.accounts.find((a) => a.id === id)
  /** A new line, or an empty one being filled in, takes what is needed to balance. */
  const rest = (d: number) => (d === 0 ? ['', ''] : d > 0 ? ['', String(d / 100)] : [String(-d / 100), ''])

  const save = useSave(async (then: 'post' | 'cancel' | null) => {
    let saved = voucher
    if (!saved || editable) {
      const body = {
        ...header, companyId: companyId || null, reference: header.reference || null, narration: header.narration || null, rowVersion: voucher?.rowVersion,
        lines: lines.map((l) => ({ accountId: l.accountId || '00000000-0000-0000-0000-000000000000', partyId: l.partyId || null, projectId: l.projectId || null, debit: Number(l.debit || 0), credit: Number(l.credit || 0), narration: l.narration || null })),
      }
      saved = await api<Voucher>(voucher ? `/finance/vouchers/${voucher.id}` : '/finance/vouchers', json(body, voucher ? 'PUT' : 'POST'))
      if (then) {
        try {
          return await api<Voucher>(`/finance/vouchers/${saved.id}/${then}`, json({ remarks: null, rowVersion: saved.rowVersion }))
        } catch (e) {
          // The draft is saved even when it cannot be posted: stay on it, and say why it was not posted.
          queryClient.setQueryData(['finance', `/vouchers/${saved.id}`], saved)
          void queryClient.invalidateQueries({ queryKey: ['finance', '/vouchers'] })
          navigate(`/finance/vouchers/${saved.id}`, { replace: true, state: { refused: e instanceof ApiError ? e.problem : { title: 'The draft is saved, but it could not be posted.' } } })
          throw e
        }
      }
      return saved
    }
    return api<Voucher>(`/finance/vouchers/${saved.id}/${then}`, json({ remarks: reason || null, rowVersion: saved.rowVersion }))
  }, [['finance'], ['statement']], (saved) => {
    setCancelling(false)
    queryClient.setQueryData(['finance', `/vouchers/${saved.id}`], saved)
    navigate(`/finance/vouchers/${saved.id}`, { replace: true, state: null })
  })
  const remove = useSave(() => api(`/finance/vouchers/${voucher!.id}`, { method: 'DELETE' }), [['finance']], () => navigate('/finance/vouchers'))
  const err = (field: string) => fieldErrors(save.problem?.errors, field)
  const problem = save.problem ?? remove.problem ?? refused
  const general = problem && (problem.errors ? Object.entries(problem.errors).filter(([k]) => k === 'lines').flatMap(([, v]) => v).join(' ') || 'Some fields need changes. They are marked below.' : problem.title)

  return (
    <div className="space-y-6">
      <PageHeader sticky back={{ to: '/finance/vouchers', label: 'Vouchers' }}
        title={voucher?.voucherNo ?? (voucher ? `Draft ${voucherTypes[voucher.voucherType].label.toLowerCase()} voucher` : 'New voucher')}
        status={voucher && <DocumentStatus status={status} labels={voucherStatuses} />}
        subtitle={editable ? voucherTypes[header.voucherType].hint : voucher && `${voucherTypes[voucher.voucherType].label} voucher of ${voucher.companyName}`}
        actions={<>
          {editable && <Button variant="secondary" disabled={save.isPending} onClick={() => save.mutate(null)}>Save draft</Button>}
          {editable && <Button disabled={save.isPending || difference !== 0 || debit === 0} title={difference ? 'Debits and credits must be equal' : undefined} onClick={() => save.mutate('post')}>Post voucher</Button>}
          {voucher && <Button variant="secondary" icon="print" onClick={() => navigate(`/finance/vouchers/${voucher.id}/print`)}>Print / PDF</Button>}
          <ActionMenu items={[
            voucher && can('finance.vouchers.manage') && { label: 'Copy to a new voucher', onSelect: () => navigate(`/finance/vouchers/new?copy=${voucher.id}`) },
            status === 2 && can('finance.vouchers.manage') && { label: 'Cancel voucher…', danger: true, onSelect: () => { setReason(''); setCancelling(true) } },
            voucher && editable && { label: 'Delete draft', danger: true, disabled: remove.isPending, onSelect: () => remove.mutate(undefined) },
          ]} />
        </>} />

      {general && !cancelling && <Alert>{general}</Alert>}
      {status === 3 && <Alert>Cancelled: {voucher?.cancelReason}</Alert>}

      <div className="grid gap-6 xl:grid-cols-[minmax(0,1fr)_22rem] xl:items-start">
        <Card title="Details">
          <fieldset disabled={!editable} className="grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
            <Field label="Voucher type" error={err('voucherType')}>
              <Select value={header.voucherType} onChange={(e) => setHeader({ ...header, voucherType: Number(e.target.value) as VoucherType })}>
                {Object.entries(voucherTypes).map(([k, t]) => <option key={k} value={k}>{t.label}</option>)}
              </Select>
            </Field>
            <Field label="Date" error={err('voucherDate')}><Input type="date" required value={header.voucherDate} onChange={(e) => setHeader({ ...header, voucherDate: e.target.value })} /></Field>
            <Field label="Company" error={err('companyId')}>
              <Select value={companyId} onChange={(e) => { setHeader({ ...header, companyId: e.target.value }); setLines(lines.map((l) => ({ ...l, projectId: '' }))) }}>
                <option value="">Select…</option>
                {companies.map((c) => <option key={c.id} value={c.id}>{c.legalName}</option>)}
                {companyId && !companies.some((c) => c.id === companyId) && <option value={companyId}>{source?.companyName}</option>}
              </Select>
            </Field>
            <Field label="Reference" error={err('reference')} hint="Such as a cheque or bill number"><Input maxLength={100} value={header.reference} onChange={(e) => setHeader({ ...header, reference: e.target.value })} /></Field>
            <Field label="Narration" error={err('narration')} hint="What this entry is for" className="sm:col-span-2 lg:col-span-3"><Textarea rows={2} maxLength={1000} value={header.narration} onChange={(e) => setHeader({ ...header, narration: e.target.value })} /></Field>
          </fieldset>
        </Card>
        <Card title="Totals">
          <dl className="space-y-1.5 text-sm" aria-live="polite">
            <MoneyRow label="Debit" value={debit / 100} />
            <MoneyRow label="Credit" value={credit / 100} />
            <MoneyRow label={difference === 0 ? 'Difference' : difference > 0 ? 'Credit still needed' : 'Debit still needed'} value={Math.abs(difference) / 100} strong />
            {voucher && (
              <div className="space-y-0.5 pt-2 text-xs text-muted">
                <p>Entered by {voucher.createdByName || 'an integration'} on {date(voucher.createdAt)}</p>
                {voucher.postedAt && <p>Posted by {voucher.postedByName} on {date(voucher.postedAt)}</p>}
                {voucher.cancelledAt && <p>Cancelled on {date(voucher.cancelledAt)}</p>}
              </div>
            )}
          </dl>
        </Card>
      </div>

      <Card title="Entries">
        <fieldset disabled={!editable} className="relative -mx-5 min-w-0 first:-mt-5 last:-mb-5 lg:overflow-x-auto">
          <table className="block w-full text-left text-sm lg:table">
            <thead className="table-head hidden lg:table-header-group">
              <tr>
                <th scope="col" className="py-2 pr-3 pl-5">Account</th>
                <th scope="col" className="px-3 py-2">Party</th>
                {own.length > 0 && <th scope="col" className="px-3 py-2">Project</th>}
                <th scope="col" className="px-3 py-2">Note</th>
                <th scope="col" className="px-3 py-2 text-right">Debit</th>
                <th scope="col" className="px-3 py-2 text-right">Credit</th>
                {editable && <th scope="col" className="w-12 py-2 pr-5"><span className="sr-only">Remove</span></th>}
              </tr>
            </thead>
            <tbody className="block divide-y divide-rule align-top lg:table-row-group">
              {lines.map((l, i) => {
                const a = account(l.accountId)
                const n = `Line ${i + 1}`
                const cell = 'min-w-0 lg:table-cell lg:px-3 lg:py-2 [&_.line-label]:lg:sr-only'
                const label = (text: string) => <span className="line-label mb-1 block text-xs text-muted">{text}</span>
                const wrong = (field: string) => err(`lines[${i}].${field}`)
                const note = (field: string) => wrong(field) && <span role="alert" className="mt-1 block text-xs text-bad">{wrong(field)!.join(' ')}</span>
                return (
                  <tr key={l.key} className="grid grid-cols-2 gap-3 px-5 py-4 lg:table-row lg:p-0">
                    <td className={cx(cell, 'col-span-2 lg:w-[26%] lg:pl-5')}>
                      {label('Account')}
                      <Select aria-label={`${n} account`} aria-invalid={!!wrong('accountId')} value={l.accountId} onChange={(e) => {
                        const next = account(e.target.value)
                        const [d, c] = !l.debit && !l.credit ? rest(difference) : [l.debit, l.credit]
                        setLine(i, { accountId: e.target.value, partyId: next?.partyKind === a?.partyKind ? l.partyId : '', debit: d, credit: c })
                      }}>
                        <option value="">Select…</option>
                        <AccountOptions chart={chart} include={(x) => x.id === l.accountId || (x.status === 1 && (!x.bankCompanyId || !companyId || x.bankCompanyId === companyId))} />
                      </Select>
                      {note('accountId')}
                    </td>
                    <td className={cx(cell, 'col-span-2 lg:w-[20%]', !a?.partyKind && 'max-lg:hidden')}>
                      {a?.partyKind ? (
                        <>
                          {label(partyKinds[a.partyKind].one)}
                          <PartySelect kind={a.partyKind} label={`${n} ${partyKinds[a.partyKind].one}`} invalid={!!wrong('partyId')} value={l.partyId} onChange={(partyId) => setLine(i, { partyId })} />
                          {note('partyId')}
                        </>
                      ) : <span className="block pt-2 text-muted">–</span>}
                    </td>
                    {own.length > 0 && (
                      <td className={cx(cell, 'col-span-2 lg:w-[14%]')}>
                        {label('Project')}
                        <Select aria-label={`${n} project`} value={l.projectId} onChange={(e) => setLine(i, { projectId: e.target.value })}>
                          <option value="">None</option>
                          {own.map((p) => <option key={p.id} value={p.id}>{p.code} · {p.name}</option>)}
                        </Select>
                        {note('projectId')}
                      </td>
                    )}
                    <td className={cx(cell, 'col-span-2')}>{label('Note')}<Input aria-label={`${n} note`} maxLength={500} value={l.narration} onChange={(e) => setLine(i, { narration: e.target.value })} />{note('narration')}</td>
                    <td className={cx(cell, 'lg:w-36')}>
                      {label('Debit')}
                      <Input aria-label={`${n} debit`} aria-invalid={!!wrong('amount')} className="w-full text-right" type="number" inputMode="decimal" step="0.01" min="0" value={l.debit} onChange={(e) => setLine(i, { debit: e.target.value, credit: '' })} />
                      {note('amount')}
                    </td>
                    <td className={cx(cell, 'lg:w-36')}>
                      {label('Credit')}
                      <Input aria-label={`${n} credit`} aria-invalid={!!wrong('amount')} className="w-full text-right" type="number" inputMode="decimal" step="0.01" min="0" value={l.credit} onChange={(e) => setLine(i, { credit: e.target.value, debit: '' })} />
                    </td>
                    {editable && <td className="col-span-2 text-right lg:table-cell lg:py-2 lg:pr-4"><IconButton icon="trash" label={`Remove line ${i + 1}`} disabled={lines.length <= 1} onClick={() => setLines(lines.filter((_, j) => j !== i))} /></td>}
                  </tr>
                )
              })}
            </tbody>
          </table>
        </fieldset>
        {editable && (
          <div className="mt-5 flex flex-wrap items-center justify-between gap-3 border-t border-rule pt-4 lg:-mt-0">
            <Button type="button" variant="secondary" icon="plus" onClick={() => { const [d, c] = rest(difference); setLines([...lines, line(d, c)]) }}>Add line</Button>
            {difference !== 0 && <p className="text-sm text-warn">{money(Math.abs(difference) / 100)} more {difference > 0 ? 'credit' : 'debit'} needed before this can be posted.</p>}
          </div>
        )}
      </Card>

      {voucher && <Attachments entityType="JournalVoucher" entityId={voucher.id} canEdit={can('finance.vouchers.manage') && status !== 3} />}

      <Modal title="Cancel voucher" open={cancelling} onClose={() => setCancelling(false)}>
        <div className="space-y-4">
          <p className="text-sm text-ink-2">The voucher leaves the books, as if it had never been posted. Its number stays used.</p>
          <Field label="Reason"><Input maxLength={500} value={reason} onChange={(e) => setReason(e.target.value)} /></Field>
          {save.problem && <Alert>{save.problem.errors ? Object.values(save.problem.errors).flat().join(' ') : save.problem.title}</Alert>}
          <DialogFooter><Button variant="danger" disabled={!reason.trim() || save.isPending} onClick={() => save.mutate('cancel')}>Cancel voucher</Button></DialogFooter>
        </div>
      </Modal>
    </div>
  )
}

function PartySelect({ kind, value, onChange, label, invalid }: { kind: PartyKind; value: string; onChange: (id: string) => void; label: string; invalid: boolean }) {
  const parties = useFinance<PartyOption[]>(`/parties/${kind}`).data
  return (
    <Select aria-label={label} aria-invalid={invalid} value={value} onChange={(e) => onChange(e.target.value)}>
      <option value="">Select {partyKinds[kind].one}…</option>
      {parties?.map((p) => <option key={p.id} value={p.id}>{p.code} · {p.name}</option>)}
    </Select>
  )
}
