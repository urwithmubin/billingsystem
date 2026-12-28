import type { Party } from '../../print/PrintSheet'

export const documentTypes = [
  { value: 1, key: 'Opening', label: 'Opening stock', short: 'Opening' },
  { value: 2, key: 'Receipt', label: 'Material receipt (GRN)', short: 'Receipt' },
  { value: 3, key: 'Issue', label: 'Issue to project', short: 'Issue' },
  { value: 4, key: 'Transfer', label: 'Store transfer', short: 'Transfer' },
  { value: 5, key: 'ReturnToVendor', label: 'Return to vendor', short: 'Vendor return' },
  { value: 6, key: 'ReturnFromProject', label: 'Return from project', short: 'Project return' },
  { value: 7, key: 'Adjustment', label: 'Stock adjustment', short: 'Adjustment' },
  { value: 8, key: 'Count', label: 'Physical count', short: 'Count' },
] as const

export const typeLabel = (v: number) => documentTypes.find((t) => t.value === v)?.short ?? String(v)

export const movementTypes = ['', 'Opening', 'Receipt', 'Issue', 'Transfer out', 'Transfer in', 'Vendor return', 'Project return', 'Adjustment', 'Reversal']

export const needsApproval = (type: number) => type === 7 || type === 8

export type StockLine = {
  id?: string
  materialId: string
  materialCode?: string
  materialName?: string
  uomId: string
  uomCode?: string
  quantity: number | null
  baseQuantity?: number
  unitCost: number | null
  brandId: string | null
  locationId: string | null
  toLocationId: string | null
  batchNo: string | null
  remarks: string | null
  brandName?: string | null
  locationCode?: string | null
  toLocationCode?: string | null
}

export type Movement = {
  id: string
  movementType: number
  movementDate: string
  materialId: string
  materialCode: string
  warehouseId: string
  warehouseCode: string
  locationId: string | null
  batchNo: string | null
  quantity: number
  unitCost: number
  value: number
  balanceAfter: number
  projectId: string | null
  sourceDocumentType: string
  sourceDocumentId: string
  sourceDocumentNo: string | null
}

export type StockDocument = {
  id: string
  documentType: number
  documentNo: string | null
  documentDate: string
  companyId: string
  warehouseId: string
  warehouseCode: string
  toWarehouseId: string | null
  projectId: string | null
  vendorId: string | null
  referenceNo: string | null
  remarks: string | null
  status: number
  createdAt: string
  approvedAt: string | null
  postedAt: string | null
  lines: StockLine[]
  movements: Movement[]
  rowVersion: number
  store: StoreAddress
  toStore: StoreAddress | null
  projectCode: string | null
  projectName: string | null
  vendor: Party | null
  projectCustomer: Party | null
}

export type StoreAddress = { code: string; name: string; address: string | null }

export type StockDocumentSummary = {
  id: string
  documentType: number
  documentNo: string | null
  documentDate: string
  warehouseCode: string
  toWarehouseCode: string | null
  projectCode: string | null
  vendorCode: string | null
  referenceNo: string | null
  status: number
  lineCount: number
}
