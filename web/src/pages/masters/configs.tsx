import { addressLines } from '../../lib/address'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { api, json } from '../../lib/api'
import { Button, IconButton, Input, Select } from '../../components/ui'
import { useOptions, type Form, type MasterConfig, type Row } from './MasterPage'

const masters = { view: ['masters.view', 'masters.manage'], manage: 'masters.manage' }
const projects = { view: ['projects.view', 'projects.manage'], manage: 'projects.manage' }
const money = (v: number | null | undefined) => (v == null ? '–' : Number(v).toLocaleString('en-IN', { maximumFractionDigits: 2 }))

const addressFields = (prefix: string, label: string) => [
  { name: `${prefix}.line1`, label: `${label} line 1`, span: true },
  { name: `${prefix}.line2`, label: `${label} line 2`, span: true },
  { name: `${prefix}.city`, label: 'City' },
  { name: `${prefix}.state`, label: 'State', hint: 'Decides CGST+SGST vs IGST' },
  { name: `${prefix}.postalCode`, label: 'PIN code' },
  { name: `${prefix}.country`, label: 'Country', hint: '2-letter code' },
]

const applicability = [{ value: 7, label: 'Sales, purchases and expenses' }, { value: 1, label: 'Sales only' }, { value: 2, label: 'Purchases only' }, { value: 4, label: 'Expenses only' }, { value: 3, label: 'Sales and purchases' }]

/* ---------- child row editors ---------- */

function MaterialExtras({ form, setForm, row }: { form: Form; setForm: (f: Form) => void; row: Row | null }) {
  const brands = useOptions({ path: '/brands', label: (r) => r.name })
  const brandRows: { brandId: string; isPreferred: boolean }[] = form.brands ?? []
  const update = (rows: typeof brandRows) => setForm({ ...form, brands: rows })
  return (
    <div className="space-y-4 border-t border-rule pt-4">
      <fieldset>
        <legend className="mb-2 text-sm font-medium text-ink-2">Approved brands</legend>
        <div className="space-y-2">
          {brandRows.map((b, i) => (
            <div key={i} className="flex items-center gap-2">
              <Select value={b.brandId} onChange={(e) => update(brandRows.map((x, j) => (j === i ? { ...x, brandId: e.target.value } : x)))}>
                <option value="">Select…</option>
                {brands.map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
              </Select>
              <label className="flex shrink-0 items-center gap-1 text-sm"><input type="radio" name="preferred" checked={b.isPreferred} onChange={() => update(brandRows.map((x, j) => ({ ...x, isPreferred: j === i })))} /> Preferred</label>
              <IconButton icon="trash" onClick={() => update(brandRows.filter((_, j) => j !== i))} label="Remove brand" />
            </div>
          ))}
          <Button type="button" variant="secondary" onClick={() => update([...brandRows, { brandId: '', isPreferred: brandRows.length === 0 }])}>Add brand</Button>
        </div>
      </fieldset>
      {row ? <Conversions materialId={row.id} baseUomId={row.baseUomId} baseUomCode={row.baseUomCode} /> : <p className="text-xs text-muted">Save the material to add unit conversions.</p>}
    </div>
  )
}

function Conversions({ materialId, baseUomId, baseUomCode }: { materialId: string; baseUomId: string; baseUomCode: string }) {
  const queryClient = useQueryClient()
  const uoms = useOptions({ path: '/uoms', label: (r) => r.code })
  const list = useQuery({ queryKey: ['conversions', materialId], queryFn: () => api<{ id: string; fromUomCode: string; toUomCode: string; factor: number }[]>(`/uom-conversions?materialId=${materialId}`) })
  const [fromUomId, setFrom] = useState('')
  const [factor, setFactor] = useState('')
  const [error, setError] = useState<string | null>(null)
  const refresh = () => queryClient.invalidateQueries({ queryKey: ['conversions', materialId] })

  async function add() {
    setError(null)
    try {
      await api('/uom-conversions', json({ materialId, fromUomId, toUomId: baseUomId, factor: Number(factor) }))
      setFrom(''); setFactor(''); refresh()
    } catch (e) { setError(e instanceof Error ? e.message : 'Could not add') }
  }

  return (
    <fieldset>
      <legend className="mb-2 text-sm font-medium text-ink-2">Unit conversions to base unit ({baseUomCode})</legend>
      <ul className="mb-2 space-y-1 text-sm">
        {list.data?.map((c) => (
          <li key={c.id} className="flex items-center justify-between rounded bg-sunken px-3 py-1.5">
            <span>1 {c.fromUomCode} = {c.factor} {c.toUomCode}</span>
            <button type="button" className="text-xs text-bad" onClick={async () => { await api(`/uom-conversions/${c.id}`, { method: 'DELETE' }); refresh() }}>Remove</button>
          </li>
        ))}
      </ul>
      <div className="flex items-center gap-2 text-sm">
        <span>1</span>
        <Select value={fromUomId} onChange={(e) => setFrom(e.target.value)} className="w-28"><option value="">Unit…</option>{uoms.filter((u) => u.value !== baseUomId).map((u) => <option key={u.value} value={u.value}>{u.label}</option>)}</Select>
        <span>=</span>
        <Input type="number" step="any" value={factor} onChange={(e) => setFactor(e.target.value)} className="w-28" />
        <span>{baseUomCode}</span>
        <Button type="button" variant="secondary" disabled={!fromUomId || !factor} onClick={add}>Add</Button>
      </div>
      {error && <p className="mt-1 text-xs text-bad">{error}</p>}
    </fieldset>
  )
}

function TaxComponents({ form, setForm }: { form: Form; setForm: (f: Form) => void }) {
  const taxes = useOptions({ path: '/tax-additions', label: (r) => `${r.code} (${r.rate}%)` })
  const rows: { taxAdditionId: string; supplyType: number }[] = form.components ?? []
  const update = (next: typeof rows) => setForm({ ...form, components: next })
  return (
    <fieldset className="border-t border-rule pt-4">
      <legend className="mb-2 text-sm font-medium text-ink-2">Taxes in this category</legend>
      <div className="space-y-2">
        {rows.map((r, i) => (
          <div key={i} className="flex gap-2">
            <Select value={r.taxAdditionId} onChange={(e) => update(rows.map((x, j) => (j === i ? { ...x, taxAdditionId: e.target.value } : x)))}>
              <option value="">Select tax…</option>
              {taxes.map((t) => <option key={t.value} value={t.value}>{t.label}</option>)}
            </Select>
            <Select value={r.supplyType} onChange={(e) => update(rows.map((x, j) => (j === i ? { ...x, supplyType: Number(e.target.value) } : x)))} className="w-44">
              <option value={0}>Always</option><option value={1}>Intra-state</option><option value={2}>Inter-state</option>
            </Select>
            <IconButton icon="trash" onClick={() => update(rows.filter((_, j) => j !== i))} label="Remove tax" />
          </div>
        ))}
        <Button type="button" variant="secondary" onClick={() => update([...rows, { taxAdditionId: '', supplyType: 0 }])}>Add tax</Button>
      </div>
    </fieldset>
  )
}

function VendorDocuments({ form, setForm }: { form: Form; setForm: (f: Form) => void }) {
  const rows: { documentType: string; documentNo: string | null; expiryDate: string | null }[] = form.documents ?? []
  const update = (next: typeof rows) => setForm({ ...form, documents: next })
  return (
    <fieldset className="border-t border-rule pt-4">
      <legend className="mb-2 text-sm font-medium text-ink-2">Documents (tracked for expiry)</legend>
      <div className="space-y-2">
        {rows.map((r, i) => (
          <div key={i} className="grid grid-cols-[1fr_1fr_150px_auto] gap-2">
            <Input placeholder="Type, e.g. Insurance" value={r.documentType} onChange={(e) => update(rows.map((x, j) => (j === i ? { ...x, documentType: e.target.value } : x)))} />
            <Input placeholder="Number" value={r.documentNo ?? ''} onChange={(e) => update(rows.map((x, j) => (j === i ? { ...x, documentNo: e.target.value } : x)))} />
            <Input type="date" value={r.expiryDate ?? ''} onChange={(e) => update(rows.map((x, j) => (j === i ? { ...x, expiryDate: e.target.value || null } : x)))} />
            <IconButton icon="trash" onClick={() => update(rows.filter((_, j) => j !== i))} label="Remove document" />
          </div>
        ))}
        <Button type="button" variant="secondary" onClick={() => update([...rows, { documentType: '', documentNo: null, expiryDate: null }])}>Add document</Button>
      </div>
    </fieldset>
  )
}

function StoreLocations({ form, setForm }: { form: Form; setForm: (f: Form) => void }) {
  const rows: { id?: string; code: string; name: string }[] = form.locations ?? []
  const update = (next: typeof rows) => setForm({ ...form, locations: next })
  return (
    <fieldset className="border-t border-rule pt-4">
      <legend className="mb-2 text-sm font-medium text-ink-2">Locations (racks, bins, zones)</legend>
      <div className="space-y-2">
        {rows.map((r, i) => (
          <div key={r.id ?? i} className="grid grid-cols-[120px_1fr_auto] gap-2">
            <Input placeholder="Code" value={r.code} onChange={(e) => update(rows.map((x, j) => (j === i ? { ...x, code: e.target.value } : x)))} />
            <Input placeholder="Name" value={r.name} onChange={(e) => update(rows.map((x, j) => (j === i ? { ...x, name: e.target.value } : x)))} />
            <IconButton icon="trash" onClick={() => update(rows.filter((_, j) => j !== i))} label="Remove location" />
          </div>
        ))}
        <Button type="button" variant="secondary" onClick={() => update([...rows, { code: '', name: '' }])}>Add location</Button>
      </div>
    </fieldset>
  )
}

function CostRates({ form, setForm }: { form: Form; setForm: (f: Form) => void }) {
  const rates: { effectiveFrom: string; hourlyCost: number | null; monthlyCost: number | null }[] = form.costRates ?? []
  const update = (rows: typeof rates) => setForm({ ...form, costRates: rows })
  return (
    <fieldset className="border-t border-rule pt-4">
      <legend className="mb-1 text-sm font-medium text-ink-2">Cost rates</legend>
      <p className="mb-2 text-xs text-muted">Each rate applies from its date until the next one, so past project costs keep the rate in force at the time.</p>
      <div className="space-y-2">
        {rates.map((r, i) => (
          <div key={i} className="flex flex-wrap items-center gap-2 text-sm">
            <Input aria-label={`Rate ${i + 1} from`} type="date" className="w-40" value={r.effectiveFrom} onChange={(e) => update(rates.map((x, j) => (j === i ? { ...x, effectiveFrom: e.target.value } : x)))} />
            <Input aria-label={`Rate ${i + 1} hourly`} type="number" min="0" step="any" placeholder="Per hour" className="w-28" value={r.hourlyCost ?? ''} onChange={(e) => update(rates.map((x, j) => (j === i ? { ...x, hourlyCost: e.target.value === '' ? null : Number(e.target.value) } : x)))} />
            <span className="text-muted">/ hour</span>
            <Input aria-label={`Rate ${i + 1} monthly`} type="number" min="0" step="any" placeholder="Per month" className="w-32" value={r.monthlyCost ?? ''} onChange={(e) => update(rates.map((x, j) => (j === i ? { ...x, monthlyCost: e.target.value === '' ? null : Number(e.target.value) } : x)))} />
            <span className="text-muted">/ month</span>
            <IconButton icon="trash" label={`Remove rate ${i + 1}`} onClick={() => update(rates.filter((_, j) => j !== i))} />
          </div>
        ))}
        <Button type="button" variant="secondary" onClick={() => update([...rates, { effectiveFrom: new Date().toISOString().slice(0, 10), hourlyCost: null, monthlyCost: null }])}>Add rate</Button>
      </div>
    </fieldset>
  )
}

/* ---------- configs ---------- */

export const masterConfigs: Record<string, MasterConfig> = {
  stores: {
    title: 'Stores', singular: 'Store', path: '/stores', view: ['store.view', 'store.manage'], manage: 'store.manage',
    columns: [
      { header: 'Name', cell: (r) => r.name },
      { header: 'Company', cell: (r) => r.companyCode, className: 'hidden md:table-cell' },
      { header: 'Locations', cell: (r) => r.locations.map((l: { code: string }) => l.code).join(', ') || '–', className: 'hidden md:table-cell' },
      { header: 'Negative stock', cell: (r) => (r.allowNegativeStock ? 'Allowed' : 'Blocked'), className: 'hidden lg:table-cell' },
    ],
    defaults: { locations: [], allowNegativeStock: false },
    fields: [
      { name: 'name', label: 'Name', required: true },
      { name: 'companyId', label: 'Company', required: true, options: { path: '/companies', label: (r) => `${r.code} · ${r.legalName}` } },
      { name: 'address', label: 'Address', type: 'textarea', span: true },
      { name: 'allowNegativeStock', label: 'Allow issuing more than is in stock', type: 'checkbox' },
    ],
    toRequest: (f) => ({ ...f, locations: (f.locations ?? []).filter((l: { code: string }) => l.code) }),
    extra: (form, setForm) => <StoreLocations form={form} setForm={setForm} />,
  },
  customers: {
    title: 'Customers', singular: 'Customer', path: '/customers', importable: true, ...masters,
    columns: [
      { header: 'Name', cell: (r) => r.legalName },
      { header: 'GSTIN', cell: (r) => r.taxRegistrationNo ?? '–', className: 'hidden md:table-cell' },
      { header: 'State', cell: (r) => r.billingAddress.state ?? '–', className: 'hidden md:table-cell' },
      { header: 'Terms', cell: (r) => `${r.paymentTermsDays} days`, className: 'hidden lg:table-cell' },
    ],
    defaults: { paymentTermsDays: 30, billingAddress: { country: 'IN' }, shippingAddress: {} },
    // A delivery address that only repeats the billing address is shown blank, so that it follows later changes.
    toForm: (r) => (addressLines(r.shippingAddress).join() === addressLines(r.billingAddress).join() ? { ...r, shippingAddress: {} } : r),
    fields: [
      { name: 'legalName', label: 'Legal name', required: true, span: true },
      { name: 'tradeName', label: 'Trade name' },
      { name: 'category', label: 'Category' },
      { name: 'taxRegistrationNo', label: 'GSTIN' },
      { name: 'pan', label: 'PAN' },
      ...addressFields('billingAddress', 'Billing address'),
      { name: 'shippingAddress.line1', label: 'Delivery address line 1', span: true, hint: 'Printed as "Ship to". Leave the delivery boxes blank when it is the billing address' },
      { name: 'shippingAddress.line2', label: 'Delivery address line 2', span: true },
      { name: 'shippingAddress.city', label: 'Delivery city' },
      { name: 'shippingAddress.state', label: 'Delivery state' },
      { name: 'shippingAddress.postalCode', label: 'Delivery PIN code' },
      { name: 'contactName', label: 'Contact person' },
      { name: 'email', label: 'Email' },
      { name: 'phone', label: 'Phone' },
      { name: 'paymentTermsDays', label: 'Payment terms (days)', type: 'number' },
      { name: 'creditLimit', label: 'Credit limit', type: 'number' },
      { name: 'defaultTaxDeductionId', label: 'Usual deduction (TDS)', options: { path: '/tax-deductions', label: (r) => `${r.code} · ${r.name}` } },
      { name: 'requiresPurchaseOrder', label: 'Every invoice needs a PO or work order', type: 'checkbox' },
    ],
  },
  vendors: {
    title: 'Vendors', singular: 'Vendor', path: '/vendors', importable: true, ...masters,
    columns: [
      { header: 'Name', cell: (r) => r.legalName },
      { header: 'Type', cell: (r) => ['', 'Service provider', 'Material supplier', 'Both'][r.vendorType], className: 'hidden md:table-cell' },
      { header: 'GSTIN', cell: (r) => r.taxRegistrationNo ?? '–', className: 'hidden md:table-cell' },
    ],
    defaults: { vendorType: 3, paymentTermsDays: 30, address: { country: 'IN' } },
    fields: [
      { name: 'legalName', label: 'Legal name', required: true, span: true },
      { name: 'tradeName', label: 'Trade name' },
      { name: 'vendorType', label: 'Type', options: [{ value: 1, label: 'Service provider' }, { value: 2, label: 'Material supplier' }, { value: 3, label: 'Both' }] },
      { name: 'taxRegistrationNo', label: 'GSTIN' },
      { name: 'pan', label: 'PAN' },
      ...addressFields('address', 'Address'),
      { name: 'contactName', label: 'Contact person' },
      { name: 'email', label: 'Email' },
      { name: 'phone', label: 'Phone' },
      { name: 'paymentTermsDays', label: 'Credit period (days)', type: 'number' },
      { name: 'bankAccountName', label: 'Bank account name' },
      { name: 'bankAccountNo', label: 'Bank account number' },
      { name: 'bankIfsc', label: 'IFSC' },
      { name: 'bankName', label: 'Bank' },
      { name: 'defaultTaxDeductionId', label: 'Usual deduction (TDS)', options: { path: '/tax-deductions', label: (r) => `${r.code} · ${r.name}` } },
    ],
    extra: (form, setForm) => <VendorDocuments form={form} setForm={setForm} />,
  },
  'material-types': {
    title: 'Material types', singular: 'Material type', path: '/material-types', ...masters,
    columns: [{ header: 'Name', cell: (r) => r.name }],
    fields: [{ name: 'name', label: 'Name', required: true }],
  },
  'material-subtypes': {
    title: 'Material subtypes', singular: 'Material subtype', path: '/material-subtypes', ...masters,
    columns: [{ header: 'Name', cell: (r) => r.name }, { header: 'Type', cell: (r) => r.parentName }],
    fields: [{ name: 'parentId', label: 'Material type', required: true, options: { path: '/material-types', label: (r) => r.name } }, { name: 'name', label: 'Name', required: true }],
  },
  materials: {
    title: 'Materials', singular: 'Material', path: '/materials', importable: true, ...masters,
    columns: [
      { header: 'Name', cell: (r) => r.name },
      { header: 'Type / subtype', cell: (r) => `${r.materialTypeName} / ${r.materialSubtypeName}`, className: 'hidden md:table-cell' },
      { header: 'Unit', cell: (r) => r.baseUomCode },
      { header: 'HSN', cell: (r) => r.hsnCode ?? '–', className: 'hidden md:table-cell' },
      { header: 'Brands', cell: (r) => r.brands.map((b: { brandName: string }) => b.brandName).join(', ') || '–', className: 'hidden lg:table-cell' },
    ],
    defaults: { isStockable: true, canPurchase: true, canSell: true, canIssue: true, brands: [] },
    fields: [
      { name: 'name', label: 'Material name', required: true, span: true },
      { name: 'materialSubtypeId', label: 'Subtype', required: true, options: { path: '/material-subtypes', label: (r) => `${r.parentName} / ${r.name}` } },
      { name: 'baseUomId', label: 'Base unit', required: true, options: { path: '/uoms', label: (r) => `${r.code} · ${r.name}` } },
      { name: 'hsnCode', label: 'HSN code' },
      { name: 'taxCategoryId', label: 'Tax category', options: { path: '/tax-categories', label: (r) => r.name } },
      { name: 'standardRate', label: 'Standard rate', type: 'number' },
      { name: 'reorderLevel', label: 'Reorder level (base unit)', type: 'number' },
      { name: 'isStockable', label: 'Stock item (tracked in store)', type: 'checkbox' },
      { name: 'canPurchase', label: 'Can purchase', type: 'checkbox' },
      { name: 'canSell', label: 'Can sell', type: 'checkbox' },
      { name: 'canIssue', label: 'Can issue to projects', type: 'checkbox' },
      { name: 'description', label: 'Description', type: 'textarea', span: true },
    ],
    toRequest: (f) => ({ ...f, brands: (f.brands ?? []).filter((b: { brandId: string }) => b.brandId) }),
    extra: (form, setForm, row) => <MaterialExtras form={form} setForm={setForm} row={row} />,
  },
  brands: {
    title: 'Brands', singular: 'Brand', path: '/brands', ...masters,
    columns: [{ header: 'Name', cell: (r) => r.name }, { header: 'Manufacturer', cell: (r) => r.manufacturer ?? '–' }],
    fields: [{ name: 'name', label: 'Name', required: true }, { name: 'manufacturer', label: 'Manufacturer' }, { name: 'country', label: 'Country', hint: '2-letter code' }],
  },
  'service-categories': {
    title: 'Service categories', singular: 'Service category', path: '/service-categories', ...masters,
    columns: [{ header: 'Name', cell: (r) => r.name }],
    fields: [{ name: 'name', label: 'Name', required: true }],
  },
  'service-subcategories': {
    title: 'Service subcategories', singular: 'Service subcategory', path: '/service-subcategories', ...masters,
    columns: [{ header: 'Name', cell: (r) => r.name }, { header: 'Category', cell: (r) => r.parentName }],
    fields: [{ name: 'parentId', label: 'Category', required: true, options: { path: '/service-categories', label: (r) => r.name } }, { name: 'name', label: 'Name', required: true }],
  },
  services: {
    title: 'Services', singular: 'Service', path: '/services', importable: true, ...masters,
    columns: [
      { header: 'Name', cell: (r) => r.name },
      { header: 'Category', cell: (r) => `${r.serviceCategoryName} / ${r.serviceSubcategoryName}`, className: 'hidden md:table-cell' },
      { header: 'SAC', cell: (r) => r.sacCode ?? '–' },
      { header: 'Rate', cell: (r) => money(r.standardRate), className: 'text-right' },
    ],
    fields: [
      { name: 'name', label: 'Service name', required: true, span: true },
      { name: 'serviceSubcategoryId', label: 'Subcategory', required: true, options: { path: '/service-subcategories', label: (r) => `${r.parentName} / ${r.name}` } },
      { name: 'sacCode', label: 'SAC code' },
      { name: 'defaultUomId', label: 'Billing unit', options: { path: '/uoms', label: (r) => `${r.code} · ${r.name}` } },
      { name: 'standardRate', label: 'Standard rate', type: 'number' },
      { name: 'taxCategoryId', label: 'Tax category', options: { path: '/tax-categories', label: (r) => r.name } },
      { name: 'description', label: 'Description', type: 'textarea', span: true },
    ],
  },
  uoms: {
    title: 'Units of measure', singular: 'Unit', path: '/uoms', ...masters,
    columns: [{ header: 'Name', cell: (r) => r.name }, { header: 'Decimals', cell: (r) => r.decimalPlaces }],
    defaults: { decimalPlaces: 0 },
    fields: [{ name: 'name', label: 'Name', required: true }, { name: 'decimalPlaces', label: 'Decimal places', type: 'number', required: true }],
  },
  'tax-additions': {
    title: 'Tax additions', singular: 'Tax addition', path: '/tax-additions', ...masters,
    columns: [{ header: 'Name', cell: (r) => r.name }, { header: 'Rate', cell: (r) => `${r.rate}%`, className: 'text-right' }, { header: 'From', cell: (r) => r.effectiveFrom, className: 'hidden md:table-cell' }],
    defaults: { appliesTo: 7, sequence: 10, effectiveFrom: new Date().toISOString().slice(0, 10) },
    fields: [
      { name: 'name', label: 'Name', required: true }, { name: 'rate', label: 'Rate (%)', type: 'number', required: true },
      { name: 'effectiveFrom', label: 'Effective from', type: 'date', required: true }, { name: 'effectiveTo', label: 'Effective to', type: 'date' },
      { name: 'appliesTo', label: 'Applies to', options: applicability }, { name: 'sequence', label: 'Calculation order', type: 'number' },
      { name: 'onPreviousTaxes', label: 'Charged on amount including earlier taxes (cess)', type: 'checkbox', span: true },
    ],
  },
  'tax-deductions': {
    title: 'Tax deductions', singular: 'Tax deduction', path: '/tax-deductions', ...masters,
    columns: [{ header: 'Name', cell: (r) => r.name }, { header: 'Section', cell: (r) => r.section ?? '–' }, { header: 'Rate', cell: (r) => `${r.rate}%`, className: 'text-right' }],
    defaults: { appliesTo: 7, sequence: 10, effectiveFrom: new Date().toISOString().slice(0, 10) },
    fields: [
      { name: 'name', label: 'Name', required: true }, { name: 'section', label: 'Section' }, { name: 'rate', label: 'Rate (%)', type: 'number', required: true },
      { name: 'effectiveFrom', label: 'Effective from', type: 'date', required: true }, { name: 'effectiveTo', label: 'Effective to', type: 'date' },
      { name: 'appliesTo', label: 'Applies to', options: applicability },
    ],
  },
  'tax-categories': {
    title: 'Tax categories', singular: 'Tax category', path: '/tax-categories', ...masters,
    columns: [{ header: 'Name', cell: (r) => r.name }, { header: 'Taxes', cell: (r) => r.components.map((c: { taxCode: string }) => c.taxCode).join(', ') || 'None' }],
    defaults: { components: [] },
    fields: [{ name: 'name', label: 'Name', required: true }],
    toRequest: (f) => ({ ...f, components: (f.components ?? []).filter((c: { taxAdditionId: string }) => c.taxAdditionId) }),
    extra: (form, setForm) => <TaxComponents form={form} setForm={setForm} />,
  },
  'cost-centers': {
    title: 'Cost centers', singular: 'Cost center', path: '/cost-centers', ...projects,
    columns: [{ header: 'Name', cell: (r) => r.name }, { header: 'Department', cell: (r) => r.department ?? '–' }],
    fields: [{ name: 'name', label: 'Name', required: true }, { name: 'department', label: 'Department' }],
  },
  projects: {
    title: 'Projects', singular: 'Project', path: '/projects', importable: true, ...projects,
    columns: [
      { header: 'Name', cell: (r) => r.name },
      { header: 'Customer', cell: (r) => r.customerName ?? '–', className: 'hidden md:table-cell' },
      { header: 'Stage', cell: (r) => ['', 'Planned', 'Active', 'On hold', 'Completed', 'Cancelled'][r.projectStatus] },
      { header: 'Budget', cell: (r) => money(r.budgetAmount), className: 'text-right hidden md:table-cell' },
    ],
    defaults: { projectStatus: 2 },
    fields: [
      { name: 'name', label: 'Project name', required: true, span: true },
      { name: 'companyId', label: 'Company', required: true, options: { path: '/companies', label: (r) => `${r.code} · ${r.legalName}` } },
      { name: 'customerId', label: 'Customer', options: { path: '/customers', label: (r) => `${r.code} · ${r.legalName}` } },
      { name: 'costCenterId', label: 'Cost center', options: { path: '/cost-centers', label: (r) => r.name } },
      { name: 'department', label: 'Department' },
      { name: 'startDate', label: 'Start date', type: 'date' },
      { name: 'endDate', label: 'End date', type: 'date' },
      { name: 'budgetAmount', label: 'Budget', type: 'number' },
      { name: 'projectStatus', label: 'Stage', options: [{ value: 1, label: 'Planned' }, { value: 2, label: 'Active' }, { value: 3, label: 'On hold' }, { value: 4, label: 'Completed' }, { value: 5, label: 'Cancelled' }] },
    ],
  },
  employees: {
    title: 'Employees', singular: 'Employee', path: '/employees', importable: true, view: ['employees.view', 'employees.manage'], manage: 'employees.manage',
    columns: [
      { header: 'Name', cell: (r) => r.name },
      { header: 'Department', cell: (r) => [r.department, r.designation].filter(Boolean).join(' · ') || '–', className: 'hidden md:table-cell' },
      { header: 'Costed by', cell: (r) => (r.costMethod === 1 ? 'Timesheet hours' : 'Allocation %'), className: 'hidden md:table-cell' },
      { header: 'Current rate', cell: (r) => { const rate = r.costRates.at(-1); return rate ? `${money(rate.hourlyCost)}/h · ${money(rate.monthlyCost)}/m` : '–' }, className: 'hidden lg:table-cell text-right' },
    ],
    defaults: { costMethod: 1, costRates: [] },
    fields: [
      { name: 'name', label: 'Name', required: true },
      { name: 'companyId', label: 'Company', required: true, options: { path: '/companies', label: (r) => `${r.code} · ${r.legalName}` } },
      { name: 'department', label: 'Department' },
      { name: 'designation', label: 'Designation' },
      { name: 'managerId', label: 'Reports to', options: { path: '/employees', label: (r) => `${r.code} · ${r.name}` } },
      { name: 'costCenterId', label: 'Cost center', options: { path: '/cost-centers', label: (r) => r.name } },
      { name: 'email', label: 'Email' },
      { name: 'phone', label: 'Phone' },
      { name: 'userId', label: 'Sign-in user', hint: 'Lets them raise their own expenses and timesheets', options: { path: '/users', label: (r) => `${r.displayName} · ${r.email}` } },
      { name: 'costMethod', label: 'Project cost from', options: [{ value: 1, label: 'Timesheet hours × hourly rate' }, { value: 2, label: 'Allocation % × monthly rate' }] },
      { name: 'joinedOn', label: 'Joined on', type: 'date' },
      { name: 'leftOn', label: 'Left on', type: 'date' },
    ],
    toRequest: (f) => ({ ...f, costRates: (f.costRates ?? []).filter((r: { effectiveFrom: string }) => r.effectiveFrom).map((r: Form) => ({ ...r, hourlyCost: r.hourlyCost ?? 0, monthlyCost: r.monthlyCost ?? 0 })) }),
    extra: (form, setForm) => <CostRates form={form} setForm={setForm} />,
  },
  'expense-categories': {
    title: 'Expense categories', singular: 'Expense category', path: '/expense-categories', view: ['expenses.manage', 'masters.manage'], manage: 'masters.manage',
    columns: [{ header: 'Name', cell: (r) => r.name }, { header: 'Project', cell: (r) => (r.requiresProject ? 'Required' : 'Optional'), className: 'hidden md:table-cell' }],
    fields: [
      { name: 'name', label: 'Name', required: true },
      { name: 'taxCategoryId', label: 'Usual GST', options: { path: '/tax-categories', label: (r) => r.name } },
      { name: 'requiresProject', label: 'Expenses in this category must name a project', type: 'checkbox', span: true },
    ],
  },
}
