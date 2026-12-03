import { useQueryClient } from '@tanstack/react-query'
import { useState, type ReactNode } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { api, json } from '../../lib/api'
import { useAccess } from '../../lib/access'
import { useAuth } from '../../lib/auth'
import { useSave } from '../../lib/useSave'
import { date, money, today } from '../../lib/format'
import { DocumentStatus } from '../../components/DocumentStatus'
import { ApprovalHistory } from '../../components/ApprovalHistory'
import { Attachments } from '../../components/Attachments'
import { Alert, Button, Field, Input, Modal, Select, fieldErrors } from '../../components/ui'
import { claimStatuses, payoutModes, type ClaimDoc, type ClaimKind } from './claimTypes'

type Action = { action: string | null; body?: Record<string, unknown> }
type Dialog = 'return' | 'reject' | 'cancel' | 'pay' | 'settle' | null

/**
 * Saves a draft (when the page passes saveDraft) and then runs a workflow action on the saved version,
 * so “Submit” on an edited draft submits what is on screen.
 */
export function useClaim<T extends ClaimDoc>(kind: ClaimKind, doc: T | null, saveDraft: (() => Promise<T>) | null) {
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const save = useSave(async ({ action, body }: Action) => {
    let current = doc
    if (saveDraft && (!current || current.header.status === 1)) current = await saveDraft()
    if (action) current = await api<T>(`${kind.api}/${current!.header.id}/${action}`, json({ ...body, rowVersion: current!.header.rowVersion }))
    return current!
  }, [[kind.api], ['approvals'], ['/expenses'], ['/advances'], ['/reimbursements']], (saved) => {
    queryClient.setQueryData([kind.api, saved.header.id], saved)
    if (!doc) navigate(`${kind.route}/${saved.header.id}`, { replace: true })
  })
  const remove = useSave(() => api(`${kind.api}/${doc!.header.id}`, { method: 'DELETE' }), [[kind.api]], () => navigate(kind.route))
  return { save, remove, savesDraft: !!saveDraft, err: (name: string) => fieldErrors(save.problem?.errors, name) }
}

type Props<T extends ClaimDoc> = {
  kind: ClaimKind
  doc: T | null
  claim: ReturnType<typeof useClaim<T>>
  editable: boolean
  /** Shown when the payee or amount is known, e.g. “₹1,250.00”. */
  subtitle?: ReactNode
  canPay?: boolean
  /** Vendor bills: the amount still to pay. Enables instalments (an amount field) and paying a partly paid bill. */
  payBalance?: number
  canSettle?: boolean
  extraButtons?: ReactNode
  /** Field names shown next to their inputs; other errors are listed at the top. */
  inlineFields?: string[]
}

/** Title, status and the workflow buttons every claim document shares, plus their dialogs. */
export function ClaimToolbar<T extends ClaimDoc>({ kind, doc, claim, editable, subtitle, canPay, payBalance, canSettle, extraButtons, inlineFields = [] }: Props<T>) {
  const { can } = useAccess()
  const { user } = useAuth()
  const [dialog, setDialog] = useState<Dialog>(null)
  const [reason, setReason] = useState('')
  const [paidOn, setPaidOn] = useState(today())
  const [mode, setMode] = useState('2')
  const [reference, setReference] = useState('')
  const [amount, setAmount] = useState('')
  const { save, remove } = claim
  const h = doc?.header
  const status = h?.status ?? 1
  const mineToApprove = h?.createdBy === user?.id

  const run = (action: string | null, body?: Record<string, unknown>) => save.mutate({ action, body }, { onSuccess: () => setDialog(null) })
  const open = (d: Dialog) => { setReason(''); setReference(''); setAmount(payBalance != null ? String(payBalance) : ''); save.setProblem(null); setDialog(d) }
  const errors = Object.entries(save.problem?.errors ?? {}).filter(([k]) => !inlineFields.some((f) => f.toLowerCase() === k.toLowerCase()) && !k.toLowerCase().startsWith('lines'))

  return (
    <>
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div>
          <Link to={kind.route} className="text-sm text-brand-700 hover:underline">← {kind.title}</Link>
          <h1 className="mt-1 flex flex-wrap items-center gap-3 text-2xl font-semibold text-slate-900">
            {h?.documentNo ?? (doc ? `Draft ${kind.singular}` : `New ${kind.singular}`)}
            {doc && <DocumentStatus status={status} labels={claimStatuses} />}
            {status === 2 && h?.pendingApprovalLevel && <span className="text-sm font-normal text-slate-500">level {h.pendingApprovalLevel}</span>}
          </h1>
          {subtitle && <p className="mt-1 text-sm text-slate-600">{subtitle}</p>}
        </div>
        <div className="flex flex-wrap gap-2">
          {editable && claim.savesDraft && <Button type="submit" variant="secondary" disabled={save.isPending}>Save draft</Button>}
          {editable && <Button type="button" disabled={save.isPending} onClick={() => run('submit')}>Submit for approval</Button>}
          {status === 2 && can('expenses.approve') && (
            <>
              <Button type="button" variant="secondary" onClick={() => open('return')}>Return…</Button>
              <Button type="button" variant="secondary" onClick={() => open('reject')}>Reject…</Button>
              <Button type="button" disabled={save.isPending} onClick={() => run('approve')} title={mineToApprove ? 'You raised this; only an admin can approve their own documents.' : undefined}>Approve</Button>
            </>
          )}
          {(status === 3 || (status === 9 && payBalance != null)) && canPay && can('expenses.pay') && <Button type="button" onClick={() => open('pay')}>Record payment…</Button>}
          {status === 5 && canSettle && can('expenses.pay') && <Button type="button" onClick={() => open('settle')}>Settle…</Button>}
          {extraButtons}
          {doc && [1, 2, 3, 4].includes(status) && !(status === 1 && !h?.documentNo) && can('expenses.manage', 'expenses.approve', 'expenses.pay') && (
            <Button type="button" variant="ghost" onClick={() => open('cancel')}>Cancel…</Button>
          )}
          {doc && status === 1 && !h?.documentNo && editable && <Button type="button" variant="ghost" onClick={() => remove.mutate(undefined)}>Delete draft</Button>}
        </div>
      </div>

      {save.problem && !save.problem.errors && !dialog && <Alert>{save.problem.title}</Alert>}
      {errors.length > 0 && !dialog && <Alert>{errors.map(([, v]) => v.join(' ')).join(' ')}</Alert>}
      {status === 4 && <Alert>Rejected: {h?.rejectReason}</Alert>}
      {status === 8 && <Alert>Cancelled: {h?.cancelReason}</Alert>}
      {h?.paidOn && status !== 6 && status !== 9 && payBalance == null && (
        <p className="rounded-md bg-green-50 px-4 py-2 text-sm text-green-800">
          Paid on {date(h.paidOn)}{h.paymentMode ? ` by ${payoutModes[h.paymentMode].toLowerCase()}` : ''}{h.paymentReference ? ` · ref ${h.paymentReference}` : ''}
        </p>
      )}

      <Modal title={{ return: 'Return for correction', reject: 'Reject', cancel: `Cancel ${kind.singular}`, pay: 'Record payment', settle: 'Settle advance', '': '' }[dialog ?? '']} open={dialog !== null} onClose={() => setDialog(null)}>
        <div className="space-y-4">
          {(dialog === 'return' || dialog === 'reject' || dialog === 'cancel') && (
            <Field label={dialog === 'return' ? 'What needs correcting?' : 'Reason'} error={fieldErrors(save.problem?.errors, 'remarks')}>
              <Input autoFocus value={reason} onChange={(e) => setReason(e.target.value)} />
            </Field>
          )}
          {dialog === 'pay' && (
            <div className="grid gap-4 sm:grid-cols-2">
              <Field label="Paid on" error={fieldErrors(save.problem?.errors, 'paidOn')}><Input type="date" value={paidOn} onChange={(e) => setPaidOn(e.target.value)} /></Field>
              <Field label="Mode" error={fieldErrors(save.problem?.errors, 'paymentMode')}>
                <Select value={mode} onChange={(e) => setMode(e.target.value)}>{Object.entries(payoutModes).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select>
              </Field>
              {payBalance != null && (
                <Field label="Amount" hint={`₹${money(payBalance)} left to pay. Enter less to pay in instalments.`} className="sm:col-span-2" error={fieldErrors(save.problem?.errors, 'amount')}>
                  <Input type="number" step="0.01" min="0.01" max={payBalance} value={amount} onChange={(e) => setAmount(e.target.value)} />
                </Field>
              )}
              <Field label="Reference (UTR, cheque no.)" className="sm:col-span-2"><Input value={reference} onChange={(e) => setReference(e.target.value)} /></Field>
            </div>
          )}
          {dialog === 'settle' && (
            <>
              <p className="text-sm text-slate-600">Approved expenses linked to this advance are adjusted against it. If they come to less than the advance, the employee refunds the balance; if more, a reimbursement for the excess is created, already approved.</p>
              <Field label="Refund reference (only if the employee returns money)" error={fieldErrors(save.problem?.errors, 'paymentReference')}>
                <Input value={reference} onChange={(e) => setReference(e.target.value)} />
              </Field>
            </>
          )}
          {save.problem && !save.problem.errors && <Alert>{save.problem.title}</Alert>}
          <div className="flex justify-end">
            <Button type="button" disabled={save.isPending || (['return', 'reject', 'cancel'].includes(dialog ?? '') && !reason.trim())}
              onClick={() => dialog === 'pay' ? run('pay', { paidOn, paymentMode: Number(mode), paymentReference: reference || null, amount: payBalance != null && amount ? Number(amount) : null })
                : dialog === 'settle' ? run('settle', { paymentReference: reference || null })
                : run(dialog, { remarks: reason })}>
              {{ return: 'Return to draft', reject: 'Reject', cancel: 'Cancel it', pay: payBalance != null ? 'Record payment' : 'Mark paid', settle: 'Settle', '': '' }[dialog ?? '']}
            </Button>
          </div>
        </div>
      </Modal>
    </>
  )
}

/** Approval history and attachments, shown under every saved claim document. */
export function ClaimFooter({ kind, doc }: { kind: ClaimKind; doc: ClaimDoc | null }) {
  const { can } = useAccess()
  if (!doc) return null
  return (
    <>
      <ApprovalHistory kind={kind.approvalKind} documentId={doc.header.id} version={doc.header.rowVersion} />
      <Attachments entityType={kind.entity} entityId={doc.header.id} canEdit={can('expenses.manage', 'expenses.pay') && doc.header.status !== 8} />
    </>
  )
}
