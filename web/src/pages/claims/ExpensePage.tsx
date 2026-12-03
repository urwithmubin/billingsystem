import { useQuery } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom'
import { api, json } from '../../lib/api'
import type { Paged } from '../../lib/types'
import { useAccess } from '../../lib/access'
import { useList } from '../../lib/options'
import { date, money, today } from '../../lib/format'
import { Alert, Button, Card, Field, Input, Select } from '../../components/ui'
import { claimKinds, payoutModes, type Advance, type ClaimSummary, type Expense, type ExpenseLine } from './claimTypes'
import { useClaimEmployees } from './ClaimParties'
import { ClaimFooter, ClaimToolbar, useClaim } from './ClaimWorkflow'

const kind = claimKinds.expenses
const emptyLine = (): ExpenseLine => ({ categoryId: '', description: null, spentOn: null, amount: null, taxCategoryId: null })

export function ExpensePage() {
  const { id } = useParams()
  const expense = useQuery({ queryKey: [kind.api, id], queryFn: () => api<Expense>(`${kind.api}/${id}`), enabled: !!id })
  if (id && !expense.data) return <p className="text-sm text-slate-500">{expense.isError ? 'This expense could not be loaded.' : 'Loading…'}</p>
  return <Editor key={expense.data?.header.rowVersion ?? 'new'} expense={expense.data ?? null} />
}

function Editor({ expense }: { expense: Expense | null }) {
  const { can } = useAccess()
  const navigate = useNavigate()
  const [params] = useSearchParams()
  const seesAll = can('expenses.view', 'expenses.approve', 'expenses.pay')
  const companies = useList('/companies')
  const projects = useList('/projects')
  const vendors = useList('/vendors', seesAll)
  const categories = useList('/expense-categories')
  const taxCategories = useList('/tax-categories', seesAll)
  const deductions = useList('/tax-deductions', seesAll)
  const { employees, meId } = useClaimEmployees()
  const h = expense?.header
  const fromAdvance = useQuery({
    queryKey: ['/advances', params.get('advanceId')], enabled: !expense && !!params.get('advanceId'),
    queryFn: () => api<Advance>(`/advances/${params.get('advanceId')}`),
  }).data?.header

  const [form, setForm] = useState(() => ({
    documentDate: h?.documentDate ?? today(), companyId: h?.companyId ?? '', payeeType: expense?.payeeType ?? 1, employeeId: h?.employeeId ?? null,
    vendorId: expense?.vendorId ?? null, projectId: h?.projectId ?? null, advanceId: expense?.advanceId ?? params.get('advanceId'), billNo: expense?.billNo ?? null,
    remarks: h?.remarks ?? null,
  }))
  const [lines, setLines] = useState<ExpenseLine[]>(() => expense?.lines.length ? expense.lines : [emptyLine()])
  const [deductionIds, setDeductionIds] = useState<string[] | null>(() => expense ? expense.taxLines.filter((t) => t.kind === 2).map((t) => t.taxId) : null)

  const employee = employees.find((e) => e.id === (form.employeeId ?? fromAdvance?.employeeId ?? meId)) ?? (employees.length === 1 ? employees[0] : undefined)
  const employeeId = form.payeeType === 1 ? employee?.id ?? form.employeeId : null
  const companyId = form.companyId || fromAdvance?.companyId || employee?.companyId || (companies.length === 1 ? companies[0].id : '')
  const projectId = form.projectId ?? (expense ? null : fromAdvance?.projectId ?? null)
  const advances = useQuery({
    queryKey: ['/advances', 'open', employeeId], enabled: !!employeeId && form.payeeType === 1,
    queryFn: () => api<Paged<ClaimSummary>>(`/advances?employeeId=${employeeId}&status=5&pageSize=50`),
  }).data?.items ?? []

  const status = h?.status ?? 1
  const editable = status === 1 && can('expenses.manage')
  const claim = useClaim<Expense>(kind, expense, editable ? () => api<Expense>(expense ? `${kind.api}/${h!.id}` : kind.api, json({
    ...form, companyId, employeeId, projectId, vendorId: form.payeeType === 2 ? form.vendorId : null, lines: lines.filter((l) => l.categoryId),
    deductionIds: form.payeeType === 2 ? deductionIds : null, rowVersion: h?.rowVersion,
  }, expense ? 'PUT' : 'POST')) : null)
  const { save, err } = claim
  const setLine = (i: number, patch: Partial<ExpenseLine>) => setLines(lines.map((l, j) => (j === i ? { ...l, ...patch } : l)))
  const lineErrors = Object.entries(save.problem?.errors ?? {}).filter(([k]) => k.toLowerCase().startsWith('lines'))

  function submit(e: FormEvent) {
    e.preventDefault()
    save.mutate({ action: null })
  }

  const payee = expense ? (expense.payeeType === 2 ? expense.vendorName : h?.employeeName) : null
  const canClaim = expense && expense.payeeType === 1 && status === 3 && !expense.advanceId && !expense.reimbursementId && can('expenses.manage')

  return (
    <form onSubmit={submit} className="space-y-6">
      <ClaimToolbar kind={kind} doc={expense} claim={claim} editable={editable} canPay={expense?.payeeType === 2} payBalance={expense?.payeeType === 2 ? expense.balance : undefined}
        subtitle={expense ? `${payee} · ₹${money(expense.netTotal)}` : undefined}
        inlineFields={['companyId', 'employeeId', 'vendorId', 'projectId', 'advanceId', 'documentDate', 'payeeType', 'billNo']}
        extraButtons={<>
          {canClaim && <Button type="button" onClick={async () => {
            const created = await api<{ header: { id: string } }>('/reimbursements', json({ expenseId: expense.header.id, remarks: null }))
            navigate(`/reimbursements/${created.header.id}`)
          }}>Claim reimbursement</Button>}
        </>} />

      {expense?.reimbursementId && (
        <p className="text-sm text-slate-600">Reimbursement: <Link className="text-brand-700 hover:underline" to={`/reimbursements/${expense.reimbursementId}`}>{expense.reimbursementNo ?? 'draft claim'}</Link></p>
      )}
      {expense?.advanceId && (
        <p className="text-sm text-slate-600">Settled against advance <Link className="text-brand-700 hover:underline" to={`/advances/${expense.advanceId}`}>{expense.advanceNo}</Link></p>
      )}

      <Card title="Expense">
        <fieldset disabled={!editable} className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
          {seesAll && (
            <Field label="Paid by / payable to" error={err('payeeType')}>
              <Select value={form.payeeType} onChange={(e) => setForm({ ...form, payeeType: Number(e.target.value) as 1 | 2, advanceId: null })}>
                <option value={1}>Employee (reimburse or settle advance)</option>
                <option value={2}>Vendor (pay the bill)</option>
              </Select>
            </Field>
          )}
          {form.payeeType === 1 ? (
            <Field label="Employee" error={err('employeeId')} hint={employees.length === 0 ? 'Your sign-in is not linked to an employee yet. Ask an admin.' : undefined}>
              <Select required value={employeeId ?? ''} onChange={(e) => setForm({ ...form, employeeId: e.target.value || null, advanceId: null })}>
                <option value="">Select…</option>
                {employees.map((x) => <option key={x.id} value={x.id}>{x.code} · {x.name}</option>)}
              </Select>
            </Field>
          ) : (
            <>
              <Field label="Vendor" error={err('vendorId')}>
                <Select required value={form.vendorId ?? ''} onChange={(e) => setForm({ ...form, vendorId: e.target.value || null })}>
                  <option value="">Select…</option>
                  {vendors.map((v) => <option key={v.id} value={v.id}>{v.code} · {v.legalName}</option>)}
                </Select>
              </Field>
              <Field label="Vendor bill no." error={err('billNo')}><Input value={form.billNo ?? ''} onChange={(e) => setForm({ ...form, billNo: e.target.value || null })} /></Field>
            </>
          )}
          <Field label="Company" error={err('companyId')}>
            <Select required value={companyId} onChange={(e) => setForm({ ...form, companyId: e.target.value, projectId: null })}>
              <option value="">Select…</option>
              {companies.map((c) => <option key={c.id} value={c.id}>{c.code} · {c.legalName}</option>)}
            </Select>
          </Field>
          <Field label="Date" error={err('documentDate')}>
            <Input type="date" required value={form.documentDate} onChange={(e) => setForm({ ...form, documentDate: e.target.value })} />
          </Field>
          <Field label="Project" error={err('projectId')}>
            <Select value={projectId ?? ''} onChange={(e) => setForm({ ...form, projectId: e.target.value || null })}>
              <option value="">–</option>
              {projects.filter((p) => !companyId || p.companyId === companyId).map((p) => <option key={p.id} value={p.id}>{p.code} · {p.name}</option>)}
            </Select>
          </Field>
          {form.payeeType === 1 && (
            <Field label="Against advance" error={err('advanceId')} hint="Leave blank to claim it as a reimbursement">
              <Select value={form.advanceId ?? ''} onChange={(e) => setForm({ ...form, advanceId: e.target.value || null })}>
                <option value="">{expense?.advanceNo ?? '–'}</option>
                {advances.filter((a) => a.id !== expense?.advanceId).map((a) => <option key={a.id} value={a.id}>{a.documentNo} · ₹{money(a.amount)} · {a.title}</option>)}
              </Select>
            </Field>
          )}
          <Field label="Remarks" className="sm:col-span-2"><Input value={form.remarks ?? ''} onChange={(e) => setForm({ ...form, remarks: e.target.value || null })} /></Field>
        </fieldset>
      </Card>

      <Card title="Lines">
        {lineErrors.length > 0 && <div className="mb-4"><Alert>{lineErrors.map(([k, v]) => `${k.replace(/^lines\[(\d+)\]\.?/i, (_, n) => `Line ${Number(n) + 1} `)}: ${v.join(' ')}`).join(' · ')}</Alert></div>}
        <fieldset disabled={!editable} className="-mx-5 min-w-0 overflow-x-auto">
          <table className="w-full min-w-[820px] text-left text-sm">
            <thead className="bg-slate-50 text-xs tracking-wide text-slate-500 uppercase">
              <tr>
                <th className="px-3 py-2 pl-5 font-medium">Category</th>
                <th className="px-3 py-2 font-medium">Description</th>
                <th className="px-3 py-2 font-medium">Spent on</th>
                <th className="px-3 py-2 font-medium">Amount</th>
                {seesAll && <th className="px-3 py-2 font-medium">GST</th>}
                <th className="px-3 py-2 pr-5 text-right font-medium">Total</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-slate-100 align-top">
              {lines.map((l, i) => (
                <tr key={i}>
                  <td className="px-3 py-2 pl-5">
                    <Select aria-label={`Line ${i + 1} category`} className="w-48" value={l.categoryId} onChange={(e) => {
                      const c = categories.find((x) => x.id === e.target.value)
                      setLine(i, { categoryId: e.target.value, taxCategoryId: c?.taxCategoryId ?? l.taxCategoryId })
                    }}>
                      <option value="">Select…</option>
                      {categories.map((c) => <option key={c.id} value={c.id}>{c.name}</option>)}
                    </Select>
                  </td>
                  <td className="px-3 py-2"><Input aria-label={`Line ${i + 1} description`} placeholder="What was it for?" value={l.description ?? ''} onChange={(e) => setLine(i, { description: e.target.value || null })} /></td>
                  <td className="px-3 py-2"><Input aria-label={`Line ${i + 1} date`} type="date" className="w-40" value={l.spentOn ?? ''} onChange={(e) => setLine(i, { spentOn: e.target.value || null })} /></td>
                  <td className="px-3 py-2"><Input aria-label={`Line ${i + 1} amount`} type="number" min="0" step="any" className="w-32" value={l.amount ?? ''} onChange={(e) => setLine(i, { amount: e.target.value === '' ? null : Number(e.target.value) })} /></td>
                  {seesAll && (
                    <td className="px-3 py-2">
                      <Select aria-label={`Line ${i + 1} GST`} className="w-32" value={l.taxCategoryId ?? ''} onChange={(e) => setLine(i, { taxCategoryId: e.target.value || null })}>
                        <option value="">No GST</option>
                        {taxCategories.map((t) => <option key={t.id} value={t.id}>{t.name}</option>)}
                      </Select>
                    </td>
                  )}
                  <td className="px-3 py-2 pr-5 text-right whitespace-nowrap">
                    {l.lineTotal != null ? money(l.lineTotal) : '–'}
                    {editable && lines.length > 1 && <div><Button type="button" variant="ghost" aria-label={`Remove line ${i + 1}`} onClick={() => setLines(lines.filter((_, j) => j !== i))}>✕</Button></div>}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </fieldset>
        {editable && <div className="mt-4"><Button type="button" variant="secondary" onClick={() => setLines([...lines, emptyLine()])}>Add line</Button></div>}
      </Card>

      <div className="grid gap-6 lg:grid-cols-[1fr_360px]">
        {form.payeeType === 2 ? (
          <Card title="Deductions">
            <fieldset disabled={!editable}>
              <p className="mb-2 text-sm text-slate-600">Tax deducted at source from the vendor's payment.</p>
              {deductionIds === null && !expense && <p className="mb-2 text-xs text-slate-500">The vendor's usual deduction is applied when you save.</p>}
              <div className="flex flex-wrap gap-x-5 gap-y-2">
                {deductions.map((d) => (
                  <label key={d.id} className="flex items-center gap-2 text-sm">
                    <input type="checkbox" checked={deductionIds?.includes(d.id) ?? false}
                      onChange={(e) => setDeductionIds(e.target.checked ? [...(deductionIds ?? []), d.id] : (deductionIds ?? []).filter((x) => x !== d.id))} />
                    {d.code}
                  </label>
                ))}
              </div>
            </fieldset>
          </Card>
        ) : <div />}
        <Card title="Totals">
          {expense ? (
            <dl className="space-y-1.5 text-sm">
              <Row label="Amount" value={expense.taxableTotal} />
              {expense.taxLines.filter((t) => t.kind === 1).map((t, i) => <Row key={i} label={`${t.code} @ ${t.rate}% (line ${t.lineNo})`} value={t.amount} />)}
              <Row label="Gross" value={expense.grossTotal} strong />
              {expense.taxLines.filter((t) => t.kind === 2).map((t) => <Row key={t.code} label={`Less ${t.code} @ ${t.rate}%`} value={-t.amount} />)}
              <Row label={expense.payeeType === 2 ? 'Payable to vendor' : 'Payable to employee'} value={expense.netTotal} strong />
              {expense.payeeType === 2 && expense.paidAmount > 0 && <Row label="Paid so far" value={-expense.paidAmount} />}
              {expense.payeeType === 2 && expense.paidAmount > 0 && <Row label="Balance to pay" value={expense.balance} strong />}
            </dl>
          ) : <p className="text-sm text-slate-500">Totals and GST are calculated when you save.</p>}
        </Card>
      </div>

      {expense && (expense.payments?.length ?? 0) > 0 && (
        <Card title="Payments to the vendor">
          <ul className="divide-y divide-slate-100 text-sm">
            {expense.payments!.map((p) => (
              <li key={p.id} className="flex flex-wrap justify-between gap-2 py-2">
                <span><span className="font-medium text-slate-900">{p.paymentNo}</span> · {date(p.paidOn)} · {payoutModes[p.mode]}{p.reference ? ` · ref ${p.reference}` : ''}</span>
                <span className="tabular-nums">₹{money(p.amount)}</span>
              </li>
            ))}
          </ul>
        </Card>
      )}

      <ClaimFooter kind={kind} doc={expense} />
    </form>
  )
}

function Row({ label, value, strong }: { label: string; value: number; strong?: boolean }) {
  return (
    <div className={`flex justify-between gap-4 ${strong ? 'border-t border-slate-100 pt-1.5 font-semibold text-slate-900' : 'text-slate-600'}`}>
      <dt>{label}</dt>
      <dd className="tabular-nums">{value < 0 ? `− ${money(-value)}` : money(value)}</dd>
    </div>
  )
}
