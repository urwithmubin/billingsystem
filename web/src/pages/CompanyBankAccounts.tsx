import { useQuery } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { api, json } from '../lib/api'
import type { BankAccount } from '../lib/types'
import { useSave } from '../lib/useSave'
import { DataTable } from '../components/DataTable'
import { Icon } from '../components/Icon'
import { Alert, Badge, Button, Card, DialogFooter, Field, Input, Modal, StatusBadge, fieldErrors } from '../components/ui'

/** The company's bank accounts. Those ticked for receipts are printed on its invoices. */
export function BankAccounts({ companyId, companyName, canEdit }: { companyId: string; companyName: string; canEdit: boolean }) {
  const [editing, setEditing] = useState<BankAccount | 'new' | null>(null)
  const accounts = useQuery({ queryKey: ['bank-accounts', companyId], queryFn: () => api<BankAccount[]>(`/companies/${companyId}/bank-accounts`) })
  const add = canEdit && <Button type="button" variant="secondary" icon="plus" onClick={() => setEditing('new')}>Add bank account</Button>

  return (
    <Card title="Bank accounts" actions={add}>
      <DataTable
        rows={accounts.data}
        loading={accounts.isLoading} error={accounts.isError}
        empty="No bank accounts yet. Accounts ticked for receipts are printed on this company's invoices."
        onRowClick={canEdit ? setEditing : undefined}
        columns={[
          { header: 'Bank', cell: (b) => <><span className="font-medium">{b.bankName}</span>{b.branchName && <span className="block text-xs text-muted">{b.branchName}</span>}</> },
          { header: 'Account number', cell: (b) => <span className="tabular-nums">{b.accountNo}</span> },
          { header: 'Account name', cell: (b) => b.accountName, className: 'hidden md:table-cell' },
          { header: 'IFSC', cell: (b) => b.ifsc ?? '–', className: 'hidden md:table-cell' },
          { header: 'Used for', cell: (b) => (
            <span className="flex gap-1.5">
              {b.useForReceipts && <Badge tone="info">Receipt</Badge>}
              {b.useForPayments && <Badge>Payment</Badge>}
            </span>
          ) },
          { header: 'Status', cell: (b) => <StatusBadge active={b.status === 1} /> },
        ]}
      />
      <Modal sheet title={editing === 'new' ? 'Add bank account' : 'Edit bank account'} open={!!editing} onClose={() => setEditing(null)}>
        {editing && <BankAccountForm companyId={companyId} companyName={companyName} account={editing === 'new' ? undefined : editing} onDone={() => setEditing(null)} />}
      </Modal>
    </Card>
  )
}

function BankAccountForm({ companyId, companyName, account, onDone }: { companyId: string; companyName: string; account?: BankAccount; onDone: () => void }) {
  const [form, setForm] = useState({
    bankName: account?.bankName ?? '',
    branchName: account?.branchName ?? '',
    accountName: account?.accountName ?? companyName,
    accountNo: account?.accountNo ?? '',
    ifsc: account?.ifsc ?? '',
    useForReceipts: account?.useForReceipts ?? true,
    useForPayments: account?.useForPayments ?? false,
    active: account ? account.status === 1 : true,
  })
  const save = useSave(() => {
    const { active, ...rest } = form
    const body = { ...rest, status: active ? 1 : 2, rowVersion: account?.rowVersion }
    return account ? api(`/bank-accounts/${account.id}`, json(body, 'PUT')) : api(`/companies/${companyId}/bank-accounts`, json(body))
  }, [['bank-accounts', companyId], ['/invoices']], onDone)

  function submit(e: FormEvent) {
    e.preventDefault()
    save.mutate(undefined)
  }

  const text = (key: 'bankName' | 'branchName' | 'accountName' | 'accountNo' | 'ifsc') => ({
    value: form[key], onChange: (e: React.ChangeEvent<HTMLInputElement>) => setForm({ ...form, [key]: e.target.value }),
  })
  const err = (field: string) => fieldErrors(save.problem?.errors, field)
  const useError = form.useForReceipts || form.useForPayments ? undefined : err('useForReceipts')

  return (
    <form onSubmit={submit} className="space-y-5">
      {save.problem && !save.problem.errors && <Alert>{save.problem.title}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Bank" error={err('bankName')}><Input {...text('bankName')} required maxLength={100} /></Field>
        <Field label="Branch" error={err('branchName')}><Input {...text('branchName')} maxLength={100} /></Field>
        <Field label="Account name" error={err('accountName')} hint="As the bank has it" className="sm:col-span-2"><Input {...text('accountName')} required maxLength={200} /></Field>
        <Field label="Account number" error={err('accountNo')}><Input {...text('accountNo')} required maxLength={40} autoComplete="off" /></Field>
        <Field label="IFSC" error={err('ifsc')}><Input {...text('ifsc')} maxLength={20} autoComplete="off" /></Field>
      </div>
      <fieldset className="space-y-3 text-sm" aria-describedby={useError && 'bank-use-error'}>
        <legend className="mb-2 font-medium text-ink-2">Use this account for</legend>
        <label className="flex items-start gap-2">
          <input type="checkbox" className="mt-0.5" checked={form.useForReceipts} onChange={(e) => setForm({ ...form, useForReceipts: e.target.checked })} />
          <span>Receipt<span className="block text-xs text-muted">Money from customers. Printed on this company's invoices.</span></span>
        </label>
        <label className="flex items-start gap-2">
          <input type="checkbox" className="mt-0.5" checked={form.useForPayments} onChange={(e) => setForm({ ...form, useForPayments: e.target.checked })} />
          <span>Payment<span className="block text-xs text-muted">Money to vendors and employees.</span></span>
        </label>
        {useError && <p id="bank-use-error" role="alert" className="flex items-start gap-1 text-xs text-bad"><Icon name="warning" className="mt-px size-3.5 shrink-0" />{useError.join(' ')}</p>}
      </fieldset>
      {account && (
        <label className="flex items-center gap-2 text-sm">
          <input type="checkbox" checked={form.active} onChange={(e) => setForm({ ...form, active: e.target.checked })} /> Active
        </label>
      )}
      <DialogFooter>
        <Button type="button" variant="secondary" onClick={onDone}>Cancel</Button>
        <Button type="submit" disabled={save.isPending}>{save.isPending ? 'Saving…' : 'Save bank account'}</Button>
      </DialogFooter>
    </form>
  )
}
