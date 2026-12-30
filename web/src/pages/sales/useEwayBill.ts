import { useQueryClient } from '@tanstack/react-query'
import { useNavigate } from 'react-router-dom'
import { api, json } from '../../lib/api'
import { useSave } from '../../lib/useSave'
import type { EwayBill } from './salesTypes'

/** Starts an e-way bill from an invoice or challan with what they already say, then opens it to complete the rest. */
export function useNewEwayBill() {
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  return useSave((source: { invoiceId?: string | null; challanId?: string | null }) => api<EwayBill>('/eway-bills', json({ ...source, distanceKm: 0, overDimensional: false })),
    [['/eway-bills'], ['/invoices'], ['/delivery-challans']], (bill) => {
      queryClient.setQueryData(['/eway-bills', bill.id], bill)
      navigate(`/sales/eway-bills/${bill.id}`)
    })
}
