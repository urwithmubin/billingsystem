export type ProjectFinance = {
  projectId: string; projectCode: string; projectName: string; customerName: string | null; stage: number; budget: number | null
  revenue: number; received: number; outstanding: number; materialCost: number; employeeCost: number; expenseCost: number
  totalCost: number; profit: number; marginPercent: number | null; budgetUsedPercent: number | null
}

export type VendorSummary = {
  vendorId: string; vendorCode: string; vendorName: string; bills: number; taxable: number; tax: number; deducted: number; net: number
  paid: number; awaitingPayment: number; awaitingApproval: number; materialReceived: number
}
