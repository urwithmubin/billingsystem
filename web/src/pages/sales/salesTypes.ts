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
  quote: LinkedDocument | null
  challans: LinkedDocument[] | null
  ewayBill: LinkedDocument | null
}

export const quoteStatuses: Record<number, { label: string; tone: Tone }> = {
  1: { label: 'Draft', tone: 'neutral' },
  2: { label: 'Sent', tone: 'info' },
  3: { label: 'Accepted', tone: 'good' },
  4: { label: 'Declined', tone: 'bad' },
  5: { label: 'Ordered', tone: 'good' },
  6: { label: 'Invoiced', tone: 'good' },
  7: { label: 'Expired', tone: 'warn' },
}

export const orderTypes: Record<number, string> = { 3: 'Sales order', 1: "Customer's PO", 2: "Customer's work order" }

export const challanStatuses: Record<number, { label: string; tone: Tone }> = {
  1: { label: 'Draft', tone: 'neutral' },
  2: { label: 'Issued', tone: 'info' },
  3: { label: 'Delivered', tone: 'good' },
  4: { label: 'Returned', tone: 'warn' },
  5: { label: 'Cancelled', tone: 'bad' },
  6: { label: 'Invoiced', tone: 'good' },
}

export const challanTypes: Record<number, string> = { 1: 'Supply, invoice to follow', 2: 'Job work', 3: 'Supply on approval', 4: 'Liquid gas', 5: 'Other than supply' }

export const transportModes: Record<number, string> = { 1: 'Road', 2: 'Rail', 3: 'Air', 4: 'Ship' }

export const ewayStatuses: Record<number, { label: string; tone: Tone }> = {
  1: { label: 'To generate', tone: 'warn' },
  2: { label: 'Generated', tone: 'good' },
  4: { label: 'Expired', tone: 'warn' },
  3: { label: 'Cancelled', tone: 'bad' },
}

/** A line of a quote, order or challan. A line of a customer's PO can be a description only, without an item. */
export type SalesLine = Omit<InvoiceLine, 'itemKind' | 'brandId'> & { itemKind: 1 | 2 | null; deliveredQuantity?: number | null }

export type LinkedDocument = { id: string; number: string | null; date?: string | null; status?: number }

/** What quotes, orders and challans have in common. */
export type SalesDocument = {
  id: string
  companyId: string
  branchId: string | null
  customerId: string
  customerCode: string
  customerName: string
  projectId: string | null
  projectCode: string | null
  shippingAddress: Address | null
  placeOfSupply: string | null
  supplyType: number
  subtotal: number
  discountTotal: number
  taxableTotal: number
  additionTotal: number
  grossTotal: number
  remarks: string | null
  terms: string | null
  lines: SalesLine[]
  taxLines: TaxLine[]
  customer: Party | null
  rowVersion: number
  status: number
}

export type Quote = SalesDocument & {
  quoteNo: string
  quoteDate: string
  validUntil: string | null
  referenceNo: string | null
  subject: string | null
  emailedAt: string | null
  declineReason: string | null
  customFields: Record<string, string>
  orders: LinkedDocument[]
  invoices: LinkedDocument[]
}

export type QuoteRow = {
  id: string; quoteDate: string; quoteNo: string; referenceNo: string | null; customerCode: string; customerName: string; projectCode: string | null
  validUntil: string | null; status: number; taxableTotal: number; grossTotal: number; emailed: boolean; customFields: Record<string, string>
}

export type CustomField = {
  id: string | null; label: string; type: 1 | 2 | 3 | 4 | 5; choices: string[]; required: boolean; showInList: boolean; showInPrint: boolean; isActive: boolean
}

export type QuoteSettings = { preferences: { validityDays: number; terms: string | null; remarks: string | null }; customFields: CustomField[] }

export type CustomerOrder = SalesDocument & {
  orderType: 1 | 2 | 3
  orderNo: string | null
  customerReference: string
  orderDate: string
  expectedDelivery: string | null
  validFrom: string | null
  validTo: string | null
  approvedValue: number
  enforceValue: boolean
  billedAmount: number
  remainingValue: number
  quote: LinkedDocument | null
  challans: LinkedDocument[]
  invoices: LinkedDocument[]
}

export type OrderRow = {
  id: string; orderType: 1 | 2 | 3; orderNo: string | null; customerReference: string; orderDate: string; expectedDelivery: string | null; validTo: string | null
  companyId: string; customerId: string; customerCode: string; customerName: string; projectId: string | null; projectCode: string | null
  approvedValue: number; grossTotal: number; billedAmount: number; remainingValue: number; status: number
}

export type Challan = SalesDocument & {
  challanNo: string | null
  challanDate: string
  challanType: number
  referenceNo: string | null
  customerOrderId: string | null
  customerOrderNo: string | null
  invoiceId: string | null
  invoiceNo: string | null
  transportMode: number | null
  transporterName: string | null
  vehicleNo: string | null
  transportDocNo: string | null
  deliveredOn: string | null
  closeReason: string | null
  ewayBill: LinkedDocument | null
}

export type ChallanRow = {
  id: string; challanDate: string; challanNo: string | null; referenceNo: string | null; customerCode: string; customerName: string
  customerOrderNo: string | null; invoiceNo: string | null; challanType: number; status: number; grossTotal: number
}

export type EwayBill = {
  id: string
  invoiceId: string | null
  challanId: string | null
  documentNo: string
  documentDate: string
  companyId: string
  companyName: string
  customerName: string
  customerTaxNo: string | null
  documentValue: number
  subSupplyType: number
  subSupplyDescription: string | null
  dispatchAddress: Address
  deliveryAddress: Address
  transportMode: number | null
  distanceKm: number
  transporterId: string | null
  transporterName: string | null
  vehicleNo: string | null
  overDimensional: boolean
  transportDocNo: string | null
  transportDocDate: string | null
  ewayBillNo: string | null
  generatedOn: string | null
  validUntil: string | null
  status: number
  cancelReason: string | null
  /** What still has to be filled in before the portal would accept it. */
  missing: string[]
  rowVersion: number
}

export type EwayBillRow = {
  id: string; documentNo: string; documentDate: string; customerName: string; ewayBillNo: string | null; generatedOn: string | null; validUntil: string | null
  vehicleNo: string | null; documentValue: number; status: number
}

export type EwayBillSource = { invoiceId: string | null; challanId: string | null; documentNo: string; documentDate: string; customerName: string; value: number }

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
