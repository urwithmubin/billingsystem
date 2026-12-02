import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useRef, useState, type FormEvent } from 'react'
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom'
import { api, json } from '../../lib/api'
import type { Paged } from '../../lib/types'
import { useAccess } from '../../lib/access'
import { useSave } from '../../lib/useSave'
import { date, money, qty, today } from '../../lib/format'
import { DataTable } from '../../components/DataTable'
import { DocumentStatus } from '../../components/DocumentStatus'
import { Alert, Button, Card, Field, Input, Modal, Select, fieldErrors } from '../../components/ui'
import { documentTypes, movementTypes, needsApproval, type StockDocument, type StockLine } from './storeTypes'

/* eslint-disable @typescript-eslint/no-explicit-any */
type Option = { id: string; code: string; name?: string; legalName?: string; [key: string]: any }
const useList = (path: string) =>
  useQuery({ queryKey: ['options', path], queryFn: () => api<Paged<Option>>(`${path}?pageSize=200&status=active`), staleTime: 30_000 }).data?.items ?? []

type Header = Omit<StockDocument, 'id' | 'lines' | 'movements' | 'status' | 'createdAt' | 'approvedAt' | 'postedAt' | 'documentNo' | 'companyId' | 'warehouseCode' | 'rowVersion'>
const emptyLine = (): StockLine => ({ materialId: '', uomId: '', quantity: null, unitCost: null, brandId: null, locationId: null, toLocationId: null, batchNo: null, remarks: null })

export function StockDocumentPage() {
  const { id } = useParams()
  const [params] = useSearchParams()
  const isNew = !id
  const doc = useQuery({ queryKey: ['/stock-documents', id], queryFn: () => api<StockDocument>(`/stock-documents/${id}`), enabled: !isNew })
  if (!isNew && !doc.data) return <p className="text-sm text-slate-500">{doc.isError ? 'This transaction could not be loaded.' : 'Loading…'}</p>
  return <Editor key={doc.data?.rowVersion ?? 'new'} doc={doc.data ?? null} newType={Number(params.get('type') ?? 2)} />
}

function Editor({ doc, newType }: { doc: StockDocument | null; newType: number }) {
  const { can } = useAccess()
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const stores = useList('/stores')
  const projects = useList('/projects')
  const vendors = useList('/vendors')
  const materials = useList('/materials')
  const uoms = useList('/uoms')
  const brands = useList('/brands')

  const [header, setHeader] = useState<Header>(() => ({
    documentType: doc?.documentType ?? newType,
    documentDate: doc?.documentDate ?? today(),
    warehouseId: doc?.warehouseId ?? '',
    toWarehouseId: doc?.toWarehouseId ?? null,
    projectId: doc?.projectId ?? null,
    vendorId: doc?.vendorId ?? null,
    referenceNo: doc?.referenceNo ?? null,
    remarks: doc?.remarks ?? null,
  }))
  const [lines, setLines] = useState<StockLine[]>(() => doc?.lines.length ? doc.lines : [emptyLine()])
  const [cancelOpen, setCancelOpen] = useState(false)
  const [reason, setReason] = useState('')

  const type = header.documentType
  const typeInfo = documentTypes.find((t) => t.value === type)!
  const status = doc?.status ?? 1
  const editable = status === 1 && can('store.manage')
  const approver = can('store.adjustments.approve')
  const store = stores.find((s) => s.id === header.warehouseId)
  const toStore = stores.find((s) => s.id === (header.toWarehouseId ?? header.warehouseId))
  const showCost = [1, 2, 6, 7, 8].includes(type)
  const quantityLabel = type === 7 ? 'Qty (+ add / − remove)' : type === 8 ? 'Counted qty' : 'Qty'

  // The latest saved version: if "Save and post" saves but posting fails, the next attempt updates the same draft.
  const latest = useRef<StockDocument | null>(doc)
  const refresh = [['/stock-documents'], ['/stock-balances']]
  const save = useSave(async (then: string | null) => {
    const current = latest.current
    let saved = current && (current.status !== 1 || !editable)
      ? current
      : await api<StockDocument>(current ? `/stock-documents/${current.id}` : '/stock-documents',
        json({ ...header, lines: lines.filter((l) => l.materialId), rowVersion: current?.rowVersion }, current ? 'PUT' : 'POST'))
    latest.current = saved
    if (then) saved = await api<StockDocument>(`/stock-documents/${saved.id}/${then}`, json({ remarks: then === 'cancel' || then === 'reject' ? reason : null, rowVersion: saved.rowVersion }))
    latest.current = saved
    return saved
  }, refresh, (saved) => {
    setCancelOpen(false)
    queryClient.setQueryData(['/stock-documents', saved.id], saved)
    if (!doc) navigate(`/store/documents/${saved.id}`, { replace: true })
  })

  const remove = useSave(() => api(`/stock-documents/${doc!.id}`, { method: 'DELETE' }), refresh, () => navigate('/store/documents'))

  const err = (name: string) => fieldErrors(save.problem?.errors, name)
  const setLine = (i: number, patch: Partial<StockLine>) => setLines(lines.map((l, j) => (j === i ? { ...l, ...patch } : l)))
  const lineErrors = Object.entries(save.problem?.errors ?? {}).filter(([k]) => k.toLowerCase().startsWith('lines'))

  function submit(e: FormEvent) {
    e.preventDefault()
    save.mutate(null)
  }

  return (
    <form onSubmit={submit} className="space-y-6">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div>
          <Link to="/store/documents" className="text-sm text-brand-700 hover:underline">← Store transactions</Link>
          <h1 className="mt-1 flex flex-wrap items-center gap-3 text-2xl font-semibold text-slate-900">
            {typeInfo.label} {doc?.documentNo && <span className="text-slate-500">{doc.documentNo}</span>}
            <DocumentStatus status={status} />
          </h1>
        </div>
        <div className="flex flex-wrap gap-2">
          {editable && <Button type="submit" variant="secondary" disabled={save.isPending}>Save draft</Button>}
          {editable && !needsApproval(type) && <Button type="button" disabled={save.isPending} onClick={() => save.mutate('post')}>Save and post</Button>}
          {editable && needsApproval(type) && <Button type="button" disabled={save.isPending} onClick={() => save.mutate('submit')}>Submit for approval</Button>}
          {status === 2 && approver && <Button type="button" variant="secondary" disabled={save.isPending} onClick={() => setCancelOpen(true)}>Return…</Button>}
          {status === 2 && approver && <Button type="button" disabled={save.isPending} onClick={() => save.mutate('approve')}>Approve</Button>}
          {status === 3 && can('store.manage') && <Button type="button" disabled={save.isPending} onClick={() => save.mutate('post')}>Post</Button>}
          {doc && status !== 5 && can('store.manage') && !(status === 1 && !doc.documentNo) && (
            <Button type="button" variant="ghost" onClick={() => { setReason(''); setCancelOpen(true) }}>Cancel…</Button>
          )}
          {doc && status === 1 && !doc.documentNo && can('store.manage') && (
            <Button type="button" variant="ghost" disabled={remove.isPending} onClick={() => remove.mutate(undefined)}>Delete draft</Button>
          )}
        </div>
      </div>

      {(save.problem && !save.problem.errors) && <Alert>{save.problem.title}</Alert>}
      {remove.problem && <Alert>{remove.problem.title}</Alert>}
      {status === 4 && <p className="text-sm text-slate-600">Posted {date(doc!.postedAt)}. Posted transactions cannot be edited; cancel to reverse the stock.</p>}

      <Card title="Details">
        <fieldset disabled={!editable} className="grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
          <Field label="Date" error={err('documentDate')}>
            <Input type="date" required value={header.documentDate} onChange={(e) => setHeader({ ...header, documentDate: e.target.value })} />
          </Field>
          <Field label={type === 4 ? 'From store' : 'Store'} error={err('warehouseId')}>
            <Select required value={header.warehouseId} onChange={(e) => setHeader({ ...header, warehouseId: e.target.value })}>
              <option value="">Select…</option>
              {stores.map((s) => <option key={s.id} value={s.id}>{s.code} · {s.name}</option>)}
            </Select>
          </Field>
          {type === 4 && (
            <Field label="To store" error={err('toWarehouseId')}>
              <Select required value={header.toWarehouseId ?? ''} onChange={(e) => setHeader({ ...header, toWarehouseId: e.target.value || null })}>
                <option value="">Select…</option>
                {stores.filter((s) => s.companyId === store?.companyId).map((s) => <option key={s.id} value={s.id}>{s.code} · {s.name}</option>)}
              </Select>
            </Field>
          )}
          {[2, 3, 6].includes(type) && (
            <Field label={type === 2 ? 'Project (optional)' : 'Project'} error={err('projectId')}>
              <Select required={type !== 2} value={header.projectId ?? ''} onChange={(e) => setHeader({ ...header, projectId: e.target.value || null })}>
                <option value="">{type === 2 ? '–' : 'Select…'}</option>
                {projects.filter((p) => !store || p.companyId === store.companyId).map((p) => <option key={p.id} value={p.id}>{p.code} · {p.name}</option>)}
              </Select>
            </Field>
          )}
          {[2, 5].includes(type) && (
            <Field label={type === 2 ? 'Vendor (optional)' : 'Vendor'} error={err('vendorId')}>
              <Select required={type === 5} value={header.vendorId ?? ''} onChange={(e) => setHeader({ ...header, vendorId: e.target.value || null })}>
                <option value="">{type === 2 ? '–' : 'Select…'}</option>
                {vendors.map((v) => <option key={v.id} value={v.id}>{v.code} · {v.legalName}</option>)}
              </Select>
            </Field>
          )}
          <Field label={type === 2 ? 'Vendor challan / invoice no.' : 'Reference'} error={err('referenceNo')}>
            <Input value={header.referenceNo ?? ''} onChange={(e) => setHeader({ ...header, referenceNo: e.target.value || null })} />
          </Field>
          <Field label="Remarks" error={err('remarks')} className="sm:col-span-2 lg:col-span-3">
            <Input value={header.remarks ?? ''} onChange={(e) => setHeader({ ...header, remarks: e.target.value || null })} />
          </Field>
        </fieldset>
      </Card>

      <Card title="Lines">
        {lineErrors.length > 0 && <div className="mb-4"><Alert>{lineErrors.map(([k, v]) => `${k.replace(/^lines\[(\d+)\]\.?/i, (_, n) => `Line ${Number(n) + 1} `)}: ${v.join(' ')}`).join(' · ')}</Alert></div>}
        <fieldset disabled={!editable} className="-mx-5 overflow-x-auto">
          <table className="w-full min-w-[900px] text-left text-sm">
            <thead className="bg-slate-50 text-xs tracking-wide text-slate-500 uppercase">
              <tr>
                <th className="px-3 py-2 pl-5 font-medium">Material</th>
                <th className="px-3 py-2 font-medium">Unit</th>
                <th className="px-3 py-2 font-medium">{quantityLabel}</th>
                {showCost && <th className="px-3 py-2 font-medium">Unit cost</th>}
                <th className="px-3 py-2 font-medium">Brand</th>
                <th className="px-3 py-2 font-medium">{type === 4 ? 'From location' : 'Location'}</th>
                {type === 4 && <th className="px-3 py-2 font-medium">To location</th>}
                <th className="px-3 py-2 font-medium">Batch</th>
                <th className="px-3 py-2 pr-5" />
              </tr>
            </thead>
            <tbody className="divide-y divide-slate-100">
              {lines.map((l, i) => {
                const material = materials.find((m) => m.id === l.materialId)
                const allowedBrands = material?.brands?.length ? brands.filter((b) => material.brands.some((mb: any) => mb.brandId === b.id)) : brands
                return (
                  <tr key={l.id ?? i}>
                    <td className="px-3 py-2 pl-5">
                      <Select aria-label={`Line ${i + 1} material`} className="min-w-56" value={l.materialId} onChange={(e) => {
                        const m = materials.find((x) => x.id === e.target.value)
                        setLine(i, { materialId: e.target.value, uomId: m?.baseUomId ?? '', brandId: null })
                      }}>
                        <option value="">Select…</option>
                        {materials.filter((m) => m.isStockable).map((m) => <option key={m.id} value={m.id}>{m.code} · {m.name}</option>)}
                      </Select>
                    </td>
                    <td className="px-3 py-2">
                      <Select aria-label={`Line ${i + 1} unit`} className="w-24" value={l.uomId} onChange={(e) => setLine(i, { uomId: e.target.value })}>
                        <option value="" />
                        {uoms.map((u) => <option key={u.id} value={u.id}>{u.code}</option>)}
                      </Select>
                    </td>
                    <td className="px-3 py-2">
                      <Input aria-label={`Line ${i + 1} quantity`} className="w-28" type="number" step="any" value={l.quantity ?? ''} onChange={(e) => setLine(i, { quantity: e.target.value === '' ? null : Number(e.target.value) })} />
                      {l.baseQuantity != null && l.uomId !== material?.baseUomId && <div className="mt-1 text-xs text-slate-500">= {qty(l.baseQuantity)} {material?.baseUomCode}</div>}
                    </td>
                    {showCost && (
                      <td className="px-3 py-2">
                        <Input aria-label={`Line ${i + 1} unit cost`} className="w-28" type="number" step="any" min="0" value={l.unitCost ?? ''} placeholder={[1, 2].includes(type) ? '' : 'Avg cost'} onChange={(e) => setLine(i, { unitCost: e.target.value === '' ? null : Number(e.target.value) })} />
                      </td>
                    )}
                    <td className="px-3 py-2">
                      <Select aria-label={`Line ${i + 1} brand`} className="w-32" value={l.brandId ?? ''} onChange={(e) => setLine(i, { brandId: e.target.value || null })}>
                        <option value="">–</option>
                        {allowedBrands.map((b) => <option key={b.id} value={b.id}>{b.name}</option>)}
                      </Select>
                    </td>
                    <td className="px-3 py-2">
                      <Select aria-label={`Line ${i + 1} location`} className="w-28" value={l.locationId ?? ''} onChange={(e) => setLine(i, { locationId: e.target.value || null })}>
                        <option value="">–</option>
                        {(store?.locations ?? []).map((x: any) => <option key={x.id} value={x.id}>{x.code}</option>)}
                      </Select>
                    </td>
                    {type === 4 && (
                      <td className="px-3 py-2">
                        <Select aria-label={`Line ${i + 1} to location`} className="w-28" value={l.toLocationId ?? ''} onChange={(e) => setLine(i, { toLocationId: e.target.value || null })}>
                          <option value="">–</option>
                          {(toStore?.locations ?? []).map((x: any) => <option key={x.id} value={x.id}>{x.code}</option>)}
                        </Select>
                      </td>
                    )}
                    <td className="px-3 py-2">
                      <Input aria-label={`Line ${i + 1} batch`} className="w-28" value={l.batchNo ?? ''} onChange={(e) => setLine(i, { batchNo: e.target.value || null })} />
                    </td>
                    <td className="px-3 py-2 pr-5 text-right">
                      {editable && lines.length > 1 && <Button type="button" variant="ghost" aria-label={`Remove line ${i + 1}`} onClick={() => setLines(lines.filter((_, j) => j !== i))}>✕</Button>}
                    </td>
                  </tr>
                )
              })}
            </tbody>
          </table>
        </fieldset>
        {editable && <div className="mt-4"><Button type="button" variant="secondary" onClick={() => setLines([...lines, emptyLine()])}>Add line</Button></div>}
      </Card>

      {doc && doc.movements.length > 0 && (
        <Card title="Stock ledger entries">
          <DataTable
            rows={doc.movements}
            columns={[
              { header: 'Date', cell: (m) => date(m.movementDate), className: 'whitespace-nowrap' },
              { header: 'Type', cell: (m) => movementTypes[m.movementType] },
              { header: 'Material', cell: (m) => m.materialCode },
              { header: 'Store', cell: (m) => m.warehouseCode },
              { header: 'Qty', cell: (m) => qty(m.quantity), className: 'text-right' },
              { header: 'Unit cost', cell: (m) => money(m.unitCost), className: 'text-right' },
              { header: 'Value', cell: (m) => money(m.value), className: 'text-right' },
              { header: 'Balance after', cell: (m) => qty(m.balanceAfter), className: 'text-right hidden md:table-cell' },
            ]}
          />
        </Card>
      )}

      <Modal title={status === 2 ? 'Return or cancel' : 'Cancel transaction'} open={cancelOpen} onClose={() => setCancelOpen(false)}>
        <div className="space-y-4">
          {status === 4 && <p className="text-sm text-slate-600">Cancelling a posted transaction writes reversing entries dated today. The original entries stay in the ledger.</p>}
          <Field label="Reason" error={err('remarks')}>
            <Input autoFocus value={reason} onChange={(e) => setReason(e.target.value)} />
          </Field>
          {save.problem && !save.problem.errors && <Alert>{save.problem.title}</Alert>}
          <div className="flex justify-end gap-2">
            {status === 2 && approver && <Button type="button" variant="secondary" disabled={!reason.trim() || save.isPending} onClick={() => save.mutate('reject')}>Return to draft</Button>}
            <Button type="button" disabled={!reason.trim() || save.isPending} onClick={() => save.mutate('cancel')}>Cancel transaction</Button>
          </div>
        </div>
      </Modal>
    </form>
  )
}
