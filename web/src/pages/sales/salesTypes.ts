import type { Tone } from '../../components/ui'
import type { Party } from '../../print/PrintSheet'
export const invoiceStatuses: Record<number, { label: string; tone: Tone }> = {
  1: { label: 'Draft', tone: 'neutral' },
  2: { label: 'Awaiting approval', tone: 'warn' },
  3: { label: 'Approved', tone: 'info' },
  4: { label: 'Posted', tone: 'info' },
  5: { label: 'Partly paid', tone: 'info' },
  6: { label: 'Paid', tone: 'good' },
  7: { label: 'Cancelled', tone: 'bad' },
}

export const orderStatuses: Record<number, { label: string; tone: Tone }> = {
  1: { label: 'Draft', tone: 'neutral' },
  2: { label: 'Active', tone: 'good' },
  3: { label: 'Closed', tone: 'neutral' },
  4: { label: 'Cancelled', tone: 'bad' },
}

export const receiptStatuses: Record<number, { label: string; tone: Tone }> = {
  1: { label: 'Posted', tone: 'good' },
  2: { label: 'Cancelled', tone: 'bad' },
}

export const paymentModes = ['', 'Cash', 'Bank transfer', 'Cheque', 'Card', 'Online / UPI', 'Other']

export type Address = { line1: string | null; line2: string | null; city: string | null; state: string | null; postalCode: string | null; country: string | null }

export type InvoiceLine = {
  lineNo?: number
  itemKind: 1 | 2
  materialId: string | null
  serviceId: string | null
  brandId: string | null
  description: string | null
  hsnSac?: string | null
  uomId: string | null
  uomCode?: string | null
  quantity: number | null
  rate: number | null
  discountPercent: number | null
  discountAmount?: number
  taxableAmount?: number
  taxCategoryId: string | null
  taxAmount?: number
  lineTotal?: number
}

export type TaxLine = { lineNo: number; kind: 1 | 2; taxId: string; code: string; name: string; rate: number; baseAmount: number; amount: number }

export type Invoice = {
  id: string
  invoiceNo: string | null
  invoiceDate: string
  dueDate: string
  companyId: string
  companyName: string
  companyTaxNo: string | null
  branchId: string | null
  customerId: string
  customerCode: string
  customerName: string
  customerTaxNo: string | null
  billingAddress: Address
  placeOfSupply: string | null
  supplyType: number
  customerOrderId: string | null
  customerOrderNo: string | null
  customerReference: string | null
  projectId: string | null
  projectCode: string | null
  subtotal: number
  discountTotal: number
  taxableTotal: number
  additionTotal: number
  grossTotal: number
  deductionTotal: number
  netTotal: number
  receivedAmount: number
  outstanding: number
  remarks: string | null
  terms: string | null
  status: number
  pendingApprovalLevel: number | null
  approvedAt: string | null
  postedAt: string | null
  cancelReason: string | null
  lines: InvoiceLine[]
  taxLines: TaxLine[]
  allocations: { receiptId: string; receiptNo: string; allocatedOn: string; amount: number; isReversed: boolean }[]
  rowVersion: number
  creditedAmount: number
  creditNotes: { id: string; creditNoteNo: string | null; creditNoteDate: string; netTotal: number; status: number }[] | null
  bankAccounts: { id: string; bankName: string; branchName: string | null; accountName: string; accountNo: string; ifsc: string | null }[] | null
  customer: Party | null
}

export type CustomerOrder = {
  id: string
  orderType: 1 | 2
  orderNo: string | null
  customerReference: string
  orderDate: string
  companyId: string
  customerId: string
  customerCode: string
  customerName: string
  projectId: string | null
  projectCode: string | null
  validFrom: string | null
  validTo: string | null
  approvedValue: number
  enforceValue: boolean
  billedAmount: number
  remainingValue: number
  remarks: string | null
  status: number
  lines: { materialId: string | null; serviceId: string | null; description: string; uomId: string | null; quantity: number; rate: number; amount?: number }[]
  rowVersion: number
}

export type Receipt = {
  id: string
  receiptNo: string
  receiptDate: string
  companyId: string
  customerId: string
  customerCode: string
  customerName: string
  projectId: string | null
  mode: number
  instrumentNo: string | null
  instrumentDate: string | null
  bankName: string | null
  amount: number
  allocatedAmount: number
  unallocated: number
  remarks: string | null
  status: number
  cancelReason: string | null
  allocations: { id: string; invoiceId: string; invoiceNo: string | null; allocatedOn: string; amount: number; isReversed: boolean }[]
  rowVersion: number
  customer: Party | null
}

export type Receivable = {
  invoiceId: string; invoiceNo: string | null; invoiceDate: string; dueDate: string; customerId: string; customerCode: string; customerName: string
  projectCode: string | null; netTotal: number; outstanding: number; daysOverdue: number
}

export const creditNoteStatuses: Record<number, { label: string; tone: Tone }> = {
  1: { label: 'Draft', tone: 'neutral' },
  2: { label: 'Posted', tone: 'info' },
  3: { label: 'Cancelled', tone: 'bad' },
}

export type CreditNote = {
  id: string; creditNoteNo: string | null; creditNoteDate: string; companyId: string; customerId: string; customerCode: string; customerName: string
  invoiceId: string; invoiceNo: string | null; invoiceDate: string; projectId: string | null; projectCode: string | null; reason: string; supplyType: number
  taxableTotal: number; additionTotal: number; grossTotal: number; deductionTotal: number; netTotal: number; status: number; postedAt: string | null
  cancelReason: string | null
  lines: { lineNo: number; invoiceLineNo: number; description: string; hsnSac: string | null; quantity: number; taxableAmount: number; taxAmount: number; lineTotal: number; uomCode: string | null }[]
  taxLines: TaxLine[]
  rowVersion: number
  placeOfSupply: string | null
  customer: Party | null
}
