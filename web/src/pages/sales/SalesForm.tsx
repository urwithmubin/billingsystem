import { useState, type ReactNode } from 'react'
import { Link } from 'react-router-dom'
import type { Problem } from '../../lib/api'
import { addressLines, hasAddress } from '../../lib/address'
import { date, money, qty } from '../../lib/format'
import { useList } from '../../lib/options'
import { DocumentStatus } from '../../components/DocumentStatus'
import { MoneyRow } from '../../components/MoneyRow'
import { Alert, Button, Card, Field, IconButton, Input, Select, Textarea, fieldErrors, type Tone } from '../../components/ui'
import type { SalesHeader, useCompany } from './salesDocument'
import type { Address, LinkedDocument, SalesDocument, SalesLine } from './salesTypes'

/** The part of a problem that no field shows. */
export function SaveProblem({ problem, shown = [] }: { problem: Problem | null; shown?: string[] }) {
  if (!problem) return null
  if (!problem.errors) return <Alert>{problem.title ?? 'This could not be saved.'}</Alert>
  const known = shown.map((s) => s.toLowerCase())
  const rest = Object.entries(problem.errors).filter(([k]) => !/^lines\[/i.test(k) && !known.includes(k.toLowerCase()) && !/^(shippingAddress|customFields)\./i.test(k))
  return <Alert>{rest.length ? rest.map(([, v]) => v.join(' ')).join(' ') : 'Some details need your attention. They are marked below.'}</Alert>
}

export function AddressFields({ value, onChange, err }: { value: Address; onChange: (a: Address) => void; err: (field: string) => string[] | undefined }) {
  const field = (key: keyof Address, label: string, props = {}) => (
    <Field label={label} error={err(key)} className={key.startsWith('line') ? 'sm:col-span-2' : undefined}>
      <Input value={value[key] ?? ''} onChange={(e) => onChange({ ...value, [key]: e.target.value || null })} {...props} />
    </Field>
  )
  return (
    <div className="grid gap-4 sm:grid-cols-2">
      {field('line1', 'Address line 1')}
      {field('line2', 'Address line 2')}
      {field('city', 'City')}
      {field('state', 'State')}
      {field('postalCode', 'PIN code', { inputMode: 'numeric' })}
      {field('country', 'Country code', { maxLength: 2 })}
    </div>
  )
}

const blankAddress: Address = { line1: null, line2: null, city: null, state: null, postalCode: null, country: 'IN' }

/** Company, customer and where the goods go. `children` are the document's own fields, after the customer. */
export function PartyCard({ header, onChange, company, onCustomer, customerLocked, err, editable, title = 'Details', children }: {
  header: SalesHeader; onChange: (h: SalesHeader) => void; company: ReturnType<typeof useCompany>; onCustomer?: (id: string) => void; customerLocked?: boolean
  err: (name: string) => string[] | undefined; editable: boolean; title?: string; children?: ReactNode
}) {
  const customers = useList('/customers')
  const projects = useList('/projects')
  const [addressing, setAddressing] = useState(false)
  const customer = customers.find((c) => c.id === header.customerId)
  const own: Address | undefined = hasAddress(customer?.shippingAddress) ? customer!.shippingAddress : customer?.billingAddress
  const shipTo = header.shippingAddress ?? own
  const addressError = ['line1', 'line2', 'city', 'state', 'postalCode', 'country'].some((k) => err(`shippingAddress.${k}`))
  return (
    <Card title={title}>
      <fieldset disabled={!editable} className="min-w-0 space-y-5">
        <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
          <Field label="Customer" error={err('customerId')}>
            <Select required disabled={customerLocked} value={header.customerId} onChange={(e) => {
              onChange({ ...header, customerId: e.target.value, shippingAddress: null, placeOfSupply: null })
              onCustomer?.(e.target.value)
            }}>
              <option value="">Select…</option>
              {customers.map((c) => <option key={c.id} value={c.id}>{c.code} · {c.legalName}</option>)}
            </Select>
          </Field>
          <Field label="Company" error={err('companyId')}>
            <Select required disabled={customerLocked} value={company.companyId} onChange={(e) => onChange({ ...header, companyId: e.target.value, branchId: null, projectId: null })}>
              <option value="">Select…</option>
              {company.companies.map((c) => <option key={c.id} value={c.id}>{c.code} · {c.legalName}</option>)}
            </Select>
          </Field>
          <Field label="Branch" error={err('branchId')} hint="Sets the number series and supplier state">
            <Select value={company.branchId ?? ''} onChange={(e) => onChange({ ...header, branchId: e.target.value || null })}>
              <option value="">–</option>
              {company.branches.map((b) => <option key={b.id} value={b.id}>{b.code} · {b.name}</option>)}
            </Select>
          </Field>
          {children}
          <Field label="Project" error={err('projectId')}>
            <Select value={header.projectId ?? ''} onChange={(e) => onChange({ ...header, projectId: e.target.value || null })}>
              <option value="">–</option>
              {projects.filter((p) => !company.companyId || p.companyId === company.companyId).map((p) => <option key={p.id} value={p.id}>{p.code} · {p.name}</option>)}
            </Select>
          </Field>
          <Field label="Place of supply (state)" error={err('placeOfSupply')} hint="Blank uses the billing state">
            <Input value={header.placeOfSupply ?? ''} onChange={(e) => onChange({ ...header, placeOfSupply: e.target.value || null })} />
          </Field>
        </div>
        {(shipTo || addressing) && (
          <div className="border-t border-rule pt-4">
            <div className="mb-2 flex min-h-9 items-center justify-between gap-3">
              <h3 className="text-sm font-medium text-ink-2">Deliver to</h3>
              {editable && !addressing && !addressError && <Button type="button" variant="ghost" onClick={() => { onChange({ ...header, shippingAddress: shipTo ?? blankAddress }); setAddressing(true) }}>Change address</Button>}
              {editable && (addressing || addressError) && <Button type="button" variant="ghost" onClick={() => { onChange({ ...header, shippingAddress: null }); setAddressing(false) }}>Use the customer's address</Button>}
            </div>
            {editable && (addressing || addressError)
              ? <AddressFields value={header.shippingAddress ?? blankAddress} onChange={(shippingAddress) => onChange({ ...header, shippingAddress })} err={(k) => err(`shippingAddress.${k}`)} />
              : <p className="text-sm text-ink-2">{shipTo && addressLines(shipTo).length ? addressLines(shipTo).map((l) => <span key={l} className="block">{l}</span>) : 'The customer has no address yet.'}</p>}
          </div>
        )}
      </fieldset>
    </Card>
  )
}

/** Totals as the API worked them out at the last save. */
export function TotalsCard({ document: d, label, children }: { document: SalesDocument | null; label: string; children?: ReactNode }) {
  const taxes = Object.entries(Object.groupBy(d?.taxLines ?? [], (t) => `${t.code} @ ${t.rate}%`))
  return (
    <Card title="Totals">
      {children}
      {d ? (
        <dl className="space-y-1.5 text-sm">
          <MoneyRow label="Subtotal" value={d.subtotal} />
          {d.discountTotal > 0 && <MoneyRow label="Discount" value={-d.discountTotal} />}
          <MoneyRow label="Taxable value" value={d.taxableTotal} strong />
          {taxes.map(([name, rows]) => <MoneyRow key={name} label={name} value={rows!.reduce((s, r) => s + r.amount, 0)} />)}
          <MoneyRow label={label} value={d.grossTotal} strong />
          <div className="pt-2 text-xs text-muted">{d.supplyType === 1 ? 'Intra-state supply (CGST + SGST)' : 'Inter-state supply (IGST)'}</div>
        </dl>
      ) : <p className="text-sm text-muted">Totals and taxes are calculated when you save.</p>}
    </Card>
  )
}

export function NotesCard({ header, onChange, err, editable, document: name }: { header: SalesHeader; onChange: (h: SalesHeader) => void; err: (name: string) => string[] | undefined; editable: boolean; document: string }) {
  if (!editable && !header.remarks && !header.terms) return null
  return (
    <Card title="Notes and terms">
      <fieldset disabled={!editable} className="space-y-4">
        <Field label="Notes to the customer" error={err('remarks')}><Input value={header.remarks ?? ''} onChange={(e) => onChange({ ...header, remarks: e.target.value || null })} /></Field>
        <Field label={`Terms printed on the ${name}`} error={err('terms')}><Textarea value={header.terms ?? ''} onChange={(e) => onChange({ ...header, terms: e.target.value || null })} /></Field>
      </fieldset>
    </Card>
  )
}

export type LinkedGroup = { label: string; to: string; items: LinkedDocument[]; statuses?: Record<number, { label: string; tone: Tone }> }

/** Documents this one was made from, or that were made from it. */
export function LinkedCard({ groups }: { groups: (LinkedGroup | false | null | undefined)[] }) {
  const rows = groups.filter((g) => !!g).flatMap((g) => g.items.map((d) => ({ ...d, group: g })))
  if (!rows.length) return null
  return (
    <Card title="Linked documents">
      <ul className="-my-2 divide-y divide-rule text-sm">
        {rows.map((d) => (
          <li key={d.id} className="flex flex-wrap items-center justify-between gap-x-4 gap-y-1 py-2">
            <span><span className="text-muted">{d.group.label}</span> <Link className="link" to={`${d.group.to}/${d.id}`}>{d.number ?? 'Draft'}</Link></span>
            <span className="flex items-center gap-3 text-ink-2">{d.date && date(d.date)}{d.status != null && d.group.statuses && <DocumentStatus status={d.status} labels={d.group.statuses} />}</span>
          </li>
        ))}
      </ul>
    </Card>
  )
}

const numberOf = (v: string) => (v === '' ? null : Number(v))

/**
 * The lines of a sales document. `goods` lists materials only (a challan); `scope` also allows a line that is only a
 * description (a customer's PO).
 */
export function LinesCard<L extends SalesLine>({ lines, onChange, blank, editable, errors, rule = 'items' }: {
  lines: L[]; onChange: (lines: L[]) => void; blank: () => L; editable: boolean; errors?: Record<string, string[]>; rule?: 'items' | 'goods' | 'scope'
}) {
  const materials = useList('/materials')
  const services = useList('/services')
  const uoms = useList('/uoms')
  const taxCategories = useList('/tax-categories')
  const set = (i: number, patch: Partial<SalesLine>) => onChange(lines.map((l, j) => (j === i ? { ...l, ...patch } : l)))
  const lineErrors = Object.entries(errors ?? {}).filter(([k]) => /^lines\[/i.test(k))
  const wrong = (i: number, ...names: string[]) => names.some((n) => fieldErrors(errors, `lines[${i}].${n}`)) || undefined
  const delivered = lines.some((l) => l.deliveredQuantity != null)
  const least = rule === 'scope' ? 0 : 1
  return (
    <Card title={rule === 'scope' ? 'Scope (optional)' : 'Lines'}>
      {lineErrors.length > 0 && <div className="mb-4"><Alert>{lineErrors.map(([k, v]) => `${k.replace(/^lines\[(\d+)\].*/i, (_, n) => `Line ${Number(n) + 1}`)}: ${v.join(' ')}`).join(' · ')}</Alert></div>}
      {lines.length > 0 && (
        <fieldset disabled={!editable} className={`relative -mx-5 min-w-0 overflow-x-auto ${lineErrors.length ? '' : '-mt-5'} ${editable ? '' : '-mb-5'}`}>
          <table className="w-full min-w-[1050px] text-left text-sm">
            <thead className="table-head">
              <tr>
                {rule !== 'goods' && <th scope="col" className="px-3 py-2 pl-5">Type</th>}
                <th scope="col" className={`w-2/5 px-3 py-2 ${rule === 'goods' ? 'pl-5' : ''}`}>Item and description</th>
                <th scope="col" className="px-3 py-2">Qty</th>
                <th scope="col" className="px-3 py-2">Unit</th>
                <th scope="col" className="px-3 py-2">Rate</th>
                <th scope="col" className="px-3 py-2">Disc %</th>
                <th scope="col" className="px-3 py-2">Tax</th>
                {delivered && <th scope="col" className="px-3 py-2 text-right">Delivered</th>}
                <th scope="col" className="px-3 py-2 text-right">Taxable</th>
                <th scope="col" className="px-3 py-2 pr-5 text-right">Total</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-rule align-top">
              {lines.map((l, i) => {
                const items = l.itemKind === 1 ? materials.filter((m) => rule === 'goods' || m.canSell) : services
                const n = `Line ${i + 1}`
                return (
                  <tr key={i}>
                    {rule !== 'goods' && (
                      <td className="px-3 py-2 pl-5">
                        <Select aria-label={`${n} type`} className="w-28" value={l.itemKind ?? ''} onChange={(e) => set(i, { itemKind: (Number(e.target.value) || null) as SalesLine['itemKind'], materialId: null, serviceId: null, uomId: null, taxCategoryId: null })}>
                          <option value={2}>Service</option>
                          <option value={1}>Material</option>
                          {rule === 'scope' && <option value="">Description</option>}
                        </Select>
                      </td>
                    )}
                    <td className={`space-y-1.5 px-3 py-2 ${rule === 'goods' ? 'pl-5' : ''}`}>
                      {l.itemKind !== null && (
                        <Select aria-label={`${n} item`} aria-invalid={wrong(i, 'materialId', 'serviceId', 'item')} className="w-full min-w-56" value={(l.itemKind === 1 ? l.materialId : l.serviceId) ?? ''} onChange={(e) => {
                          const item = items.find((x) => x.id === e.target.value)
                          set(i, {
                            materialId: l.itemKind === 1 ? e.target.value || null : null, serviceId: l.itemKind === 2 ? e.target.value || null : null,
                            uomId: (l.itemKind === 1 ? item?.baseUomId : item?.defaultUomId) ?? null, taxCategoryId: item?.taxCategoryId ?? null,
                            rate: l.rate ?? item?.standardRate ?? null, description: null,
                          })
                        }}>
                          <option value="">Select…</option>
                          {items.map((x) => <option key={x.id} value={x.id}>{x.code} · {x.name}</option>)}
                        </Select>
                      )}
                      <Input aria-label={`${n} description`} aria-invalid={wrong(i, 'description')} className="w-full min-w-56" placeholder={l.itemKind === null ? 'Description' : 'Description (defaults to the item name)'} value={l.description ?? ''} onChange={(e) => set(i, { description: e.target.value || null })} />
                      {l.hsnSac && <div className="text-xs text-muted">{l.itemKind === 2 ? 'SAC' : 'HSN'} {l.hsnSac}</div>}
                    </td>
                    <td className="px-3 py-2"><Input aria-label={`${n} quantity`} aria-invalid={wrong(i, 'quantity')} className="w-20" type="number" step="any" min="0" value={l.quantity ?? ''} onChange={(e) => set(i, { quantity: numberOf(e.target.value) })} /></td>
                    <td className="px-3 py-2">
                      <Select aria-label={`${n} unit`} aria-invalid={wrong(i, 'uomId')} className="w-24" value={l.uomId ?? ''} onChange={(e) => set(i, { uomId: e.target.value || null })}>
                        <option value="">–</option>
                        {uoms.map((u) => <option key={u.id} value={u.id}>{u.code}</option>)}
                      </Select>
                    </td>
                    <td className="px-3 py-2"><Input aria-label={`${n} rate`} aria-invalid={wrong(i, 'rate')} className="w-28" type="number" step="any" min="0" value={l.rate ?? ''} onChange={(e) => set(i, { rate: numberOf(e.target.value) })} /></td>
                    <td className="px-3 py-2"><Input aria-label={`${n} discount`} aria-invalid={wrong(i, 'discountPercent')} className="w-20" type="number" step="any" min="0" max="100" value={l.discountPercent ?? ''} onChange={(e) => set(i, { discountPercent: numberOf(e.target.value) })} /></td>
                    <td className="px-3 py-2">
                      <Select aria-label={`${n} tax`} aria-invalid={wrong(i, 'taxCategoryId')} className="w-28" value={l.taxCategoryId ?? ''} onChange={(e) => set(i, { taxCategoryId: e.target.value || null })}>
                        <option value="">No tax</option>
                        {taxCategories.map((t) => <option key={t.id} value={t.id}>{t.name}</option>)}
                      </Select>
                    </td>
                    {delivered && <td className="px-3 pt-3.5 pb-2 text-right whitespace-nowrap tabular-nums">{l.deliveredQuantity == null ? '–' : `${qty(l.deliveredQuantity)} of ${qty(l.quantity)}`}</td>}
                    <td className="px-3 pt-3.5 pb-2 text-right whitespace-nowrap tabular-nums">{l.taxableAmount != null ? money(l.taxableAmount) : '–'}</td>
                    <td className="px-3 pt-3.5 pb-2 pr-5 text-right whitespace-nowrap tabular-nums">
                      {l.lineTotal != null ? money(l.lineTotal) : '–'}
                      {editable && lines.length > least && <div><IconButton icon="trash" label={`Remove line ${i + 1}`} onClick={() => onChange(lines.filter((_, j) => j !== i))} /></div>}
                    </td>
                  </tr>
                )
              })}
            </tbody>
          </table>
        </fieldset>
      )}
      {lines.length === 0 && !editable && <p className="text-sm text-muted">No lines. The order has a value only.</p>}
      {editable && <div className={lines.length ? 'mt-4' : ''}><Button type="button" variant="secondary" icon="plus" onClick={() => onChange([...lines, blank()])}>Add line</Button></div>}
    </Card>
  )
}
