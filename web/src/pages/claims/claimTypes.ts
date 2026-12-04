/** Shared by expenses, travel requests, advances and reimbursements (same numbers as the API's ClaimStatus). */
export const claimStatuses: Record<number, { label: string; tone: string }> = {
  1: { label: 'Draft', tone: 'bg-slate-100 text-slate-700 ring-slate-200' },
  2: { label: 'Submitted', tone: 'bg-amber-50 text-amber-800 ring-amber-200' },
  3: { label: 'Approved', tone: 'bg-sky-50 text-sky-800 ring-sky-200' },
  4: { label: 'Rejected', tone: 'bg-red-50 text-red-700 ring-red-200' },
  5: { label: 'Paid', tone: 'bg-green-50 text-green-700 ring-green-200' },
  6: { label: 'Settled', tone: 'bg-green-50 text-green-700 ring-green-200' },
  7: { label: 'Completed', tone: 'bg-green-50 text-green-700 ring-green-200' },
  8: { label: 'Cancelled', tone: 'bg-slate-100 text-slate-500 ring-slate-200' },
  9: { label: 'Partly paid', tone: 'bg-teal-50 text-teal-700 ring-teal-200' },
}

export const payoutModes: Record<number, string> = { 1: 'Cash', 2: 'Bank transfer', 3: 'Cheque', 4: 'Card', 5: 'Online / UPI', 6: 'Other' }

export type ClaimHeader = {
  id: string; documentNo: string | null; documentDate: string; companyId: string; employeeId: string | null; employeeCode: string | null; employeeName: string | null
  projectId: string | null; projectCode: string | null; remarks: string | null; status: number; pendingApprovalLevel: number | null; approvedAt: string | null
  rejectReason: string | null; cancelReason: string | null; paidOn: string | null; paymentMode: number | null; paymentReference: string | null
  createdBy: string | null; rowVersion: number
}

export type ClaimSummary = {
  id: string; documentNo: string | null; documentDate: string; employeeId: string | null; employeeName: string | null; payeeName: string | null
  projectCode: string | null; title: string; amount: number; status: number; rowVersion: number
}

export type ClaimDoc = { header: ClaimHeader }

export type ExpenseLine = { categoryId: string; description: string | null; spentOn: string | null; amount: number | null; taxCategoryId: string | null; categoryName?: string; taxAmount?: number; lineTotal?: number }
export type Expense = ClaimDoc & {
  payeeType: 1 | 2; vendorId: string | null; vendorName: string | null; billNo: string | null; costCenterId: string | null; advanceId: string | null; advanceNo: string | null
  taxableTotal: number; taxTotal: number; grossTotal: number; deductionTotal: number; netTotal: number; lines: ExpenseLine[]
  taxLines: { lineNo: number; kind: 1 | 2; taxId: string; code: string; name: string; rate: number; baseAmount: number; amount: number }[]
  reimbursementId: string | null; reimbursementNo: string | null
  paidAmount: number; balance: number
  payments: { id: string; paymentNo: string; paidOn: string; amount: number; mode: number; reference: string | null }[] | null
}
export type Travel = ClaimDoc & { purpose: string; fromLocation: string; toLocation: string; departOn: string; returnOn: string; estimatedCost: number; advancedAmount: number }
export type Advance = ClaimDoc & {
  purpose: string; amount: number; travelRequestId: string | null; travelRequestNo: string | null; requiredBy: string | null; settledExpenses: number
  refundAmount: number; refundReference: string | null; additionalAmount: number; settledOn: string | null
  expenses: { expenseId: string; expenseNo: string | null; expenseDate: string; netTotal: number; status: number; adjustedAmount: number | null }[]
  reimbursementId: string | null; reimbursementNo: string | null
}
export type Reimbursement = ClaimDoc & { expenseId: string | null; expenseNo: string | null; advanceId: string | null; advanceNo: string | null; amount: number }

export type ClaimKind = { key: string; api: string; route: string; title: string; singular: string; approvalKind: string; entity: string; amountLabel: string }

export const claimKinds = {
  expenses: { key: 'expenses', api: '/expenses', route: '/expenses', title: 'Expenses', singular: 'expense', approvalKind: 'Expense', entity: 'Expense', amountLabel: 'Net' },
  travel: { key: 'travel', api: '/travel-requests', route: '/travel', title: 'Travel requests', singular: 'travel request', approvalKind: 'TravelRequest', entity: 'TravelRequest', amountLabel: 'Estimate' },
  advances: { key: 'advances', api: '/advances', route: '/advances', title: 'Advances', singular: 'advance', approvalKind: 'Advance', entity: 'Advance', amountLabel: 'Amount' },
  reimbursements: { key: 'reimbursements', api: '/reimbursements', route: '/reimbursements', title: 'Reimbursements', singular: 'reimbursement', approvalKind: 'Reimbursement', entity: 'Reimbursement', amountLabel: 'Amount' },
} satisfies Record<string, ClaimKind>
