import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useRef } from 'react'
import { useNavigate } from 'react-router-dom'
import { api, json } from '../../lib/api'
import type { Paged } from '../../lib/types'
import { useList } from '../../lib/options'
import { useSave } from '../../lib/useSave'
import { fieldErrors } from '../../components/ui'
import type { Address, SalesDocument, SalesLine } from './salesTypes'

/** The fields that quotes, orders and challans share. */
export type SalesHeader = {
  companyId: string; branchId: string | null; customerId: string; projectId: string | null; placeOfSupply: string | null
  shippingAddress: Address | null; remarks: string | null; terms: string | null
}

export const headerOf = (d: Partial<SalesDocument> | null): SalesHeader => ({
  companyId: d?.companyId ?? '', branchId: d?.branchId ?? null, customerId: d?.customerId ?? '', projectId: d?.projectId ?? null, placeOfSupply: d?.placeOfSupply ?? null,
  shippingAddress: d?.shippingAddress ?? null, remarks: d?.remarks ?? null, terms: d?.terms ?? null,
})

type Branch = { id: string; code: string; name: string }

/** The only company, and its only branch, are chosen without asking. */
export function useCompany(header: { companyId: string; branchId: string | null }, isNew: boolean) {
  const companies = useList('/companies')
  const companyId = header.companyId || (companies.length === 1 ? companies[0].id : '')
  const data = useQuery({
    queryKey: ['branches', companyId], enabled: !!companyId, retry: false,
    queryFn: () => api<Branch[] | Paged<Branch>>(`/companies/${companyId}/branches`),
  }).data
  const branches = Array.isArray(data) ? data : data?.items ?? []
  return { companies, companyId, branches, branchId: header.branchId ?? (isNew && branches.length === 1 ? branches[0].id : null) }
}

/**
 * Saves a document and then runs an action on it, such as "issue". When the action fails the document is already saved,
 * so the next try updates it instead of making another.
 */
export function useSalesDocument<T extends { id: string; rowVersion: number }>({ path, home, record, editable, body, invalidate = [], onSaved }: {
  path: string; home: string; record: T | null; editable: boolean; body: () => object; invalidate?: string[]; onSaved?: (saved: T) => void
}) {
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const latest = useRef<T | null>(record)
  const save = useSave(async (then: { action?: string; open?: string; remarks?: string; date?: string }) => {
    const current = latest.current
    let saved = current && !editable
      ? current
      : await api<T>(current ? `${path}/${current.id}` : path, json({ ...body(), rowVersion: current?.rowVersion }, current ? 'PUT' : 'POST'))
    latest.current = saved
    if (then.action) saved = await api<T>(`${path}/${saved.id}/${then.action}`, json({ remarks: then.remarks || null, date: then.date || null, rowVersion: saved.rowVersion }))
    latest.current = saved
    return { saved, open: then.open }
  }, [[path], ...invalidate.map((k) => [k])], ({ saved, open }) => {
    queryClient.setQueryData([path, saved.id], saved)
    onSaved?.(saved)
    if (!record || open) navigate(`${home}/${saved.id}${open ? `?${open}` : ''}`, { replace: true })
  })
  const remove = useSave(() => api(`${path}/${record!.id}`, { method: 'DELETE' }), [[path], ...invalidate.map((k) => [k])], () => navigate(home))
  const err = (name: string) => fieldErrors(save.problem?.errors, name)
  return { save, remove, err, busy: save.isPending || remove.isPending }
}

export const partyFields = ['companyId', 'branchId', 'customerId', 'projectId', 'placeOfSupply', 'remarks', 'terms']

export const blankLine = (itemKind: 1 | 2 | null = 1): SalesLine => ({
  itemKind, materialId: null, serviceId: null, description: null, uomId: null, quantity: 1, rate: null, discountPercent: null, taxCategoryId: null,
})

/** A saved line as the start of another document: what the customer pays for, without the worked-out amounts. */
export const copyLine = (l: SalesLine, quantity = l.quantity): SalesLine => ({
  itemKind: l.itemKind, materialId: l.materialId, serviceId: l.serviceId, description: l.description, uomId: l.uomId, quantity, rate: l.rate,
  discountPercent: l.discountPercent, taxCategoryId: l.taxCategoryId, hsnSac: l.hsnSac,
})

/** Lines as the API takes them; rows without an item or a description are left out. */
export const linesBody = (lines: SalesLine[]) => lines.filter((l) => l.materialId || l.serviceId || (l.itemKind === null && l.description)).map((l) => ({
  materialId: l.materialId, serviceId: l.serviceId, description: l.description, uomId: l.uomId, quantity: l.quantity ?? 0, rate: l.rate ?? 0,
  discountPercent: l.discountPercent, taxCategoryId: l.taxCategoryId,
}))
