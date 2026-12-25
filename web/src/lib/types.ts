export type RecordStatus = 1 | 2

export type Paged<T> = { items: T[]; page: number; pageSize: number; total: number }

export type Address = {
  line1: string | null
  line2: string | null
  city: string | null
  state: string | null
  postalCode: string | null
  country: string | null
}

export type Currency = { id: string; code: string; name: string; symbol: string | null; decimalPlaces: number }

export type Company = {
  id: string
  code: string
  legalName: string
  tradeName: string | null
  taxRegistrationNo: string | null
  pan: string | null
  baseCurrencyId: string
  baseCurrencyCode: string | null
  timeZone: string
  dateFormat: string
  address: Address
  email: string | null
  phone: string | null
  invoiceFooter: string | null
  status: RecordStatus
  branchCount: number
  rowVersion: number
}

export type Branch = {
  id: string
  companyId: string
  code: string
  name: string
  taxRegistrationNo: string | null
  address: Address
  status: RecordStatus
  rowVersion: number
}

/** One company can have several. Accounts used for receipts are printed on its invoices. */
export type BankAccount = {
  id: string
  companyId: string
  bankName: string
  branchName: string | null
  accountName: string
  accountNo: string
  ifsc: string | null
  useForReceipts: boolean
  useForPayments: boolean
  status: RecordStatus
  rowVersion: number
}

export type FinancialYear = { id: string; companyId: string; code: string; startDate: string; endDate: string; isClosed: boolean }
