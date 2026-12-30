import { StrictMode, type ReactNode } from 'react'
import { createRoot } from 'react-dom/client'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { BrowserRouter, Navigate, Route, Routes, useLocation } from 'react-router-dom'
import './index.css'
import { AuthProvider, useAuth } from './lib/auth'
import { AppShell } from './components/AppShell'
import { AccountPage } from './pages/AccountPage'
import { ForgotPasswordPage, ResetPasswordPage } from './pages/PasswordResetPages'
import { RecurringInvoicesPage } from './pages/sales/RecurringInvoicesPage'
import { ReportsCenterPage } from './pages/reports/ReportsCenterPage'
import { ReportSchedulesPage } from './pages/reports/ReportSchedulesPage'
import { LoginPage } from './pages/LoginPage'
import { DashboardPage } from './pages/DashboardPage'
import { CompaniesPage } from './pages/CompaniesPage'
import { CompanyDetailPage } from './pages/CompanyDetailPage'
import { UsersPage } from './pages/setup/UsersPage'
import { RolesPage } from './pages/setup/RolesPage'
import { NumberingPage } from './pages/setup/NumberingPage'
import { AuditPage } from './pages/setup/AuditPage'
import { MasterRoute } from './pages/masters/MasterRoute'
import { SignupPage, VerifySignupPage } from './pages/SignupPages'
import { PlansPage } from './pages/platform/PlansPage'
import { SubscriptionPage } from './pages/setup/SubscriptionPage'
import { MappingsPage } from './pages/accounting/MappingsPage'
import { ExportsPage } from './pages/accounting/ExportsPage'
import { StockDocumentsPage } from './pages/store/StockDocumentsPage'
import { StockDocumentPage } from './pages/store/StockDocumentPage'
import { StockPage } from './pages/store/StockPage'
import { StockLedgerPage } from './pages/store/StockLedgerPage'
import { InvoicesPage } from './pages/sales/InvoicesPage'
import { InvoicePage } from './pages/sales/InvoicePage'
import { InvoicePrintPage } from './pages/sales/InvoicePrintPage'
import { CreditNotePrintPage, ReceiptPrintPage } from './pages/sales/SalesPrintPages'
import { StockDocumentPrintPage } from './pages/store/StockDocumentPrintPage'
import { AdvancePrintPage, ExpensePrintPage, ReimbursementPrintPage, TravelPrintPage } from './pages/claims/ClaimPrintPages'
import { OrdersPage } from './pages/sales/OrdersPage'
import { OrderPage } from './pages/sales/OrderPage'
import { QuotesPage } from './pages/sales/QuotesPage'
import { QuotePage } from './pages/sales/QuotePage'
import { ChallansPage } from './pages/sales/ChallansPage'
import { ChallanPage } from './pages/sales/ChallanPage'
import { EwayBillsPage } from './pages/sales/EwayBillsPage'
import { EwayBillPage } from './pages/sales/EwayBillPage'
import { ChallanPrintPage, OrderPrintPage, QuotePrintPage } from './pages/sales/SalesDocumentPrintPages'
import { ReceiptsPage } from './pages/sales/ReceiptsPage'
import { ReceiptPage } from './pages/sales/ReceiptPage'
import { ReceivablesPage } from './pages/sales/ReceivablesPage'
import { ClaimsPage } from './pages/claims/ClaimsPage'
import { claimKinds } from './pages/claims/claimTypes'
import { ExpensePage } from './pages/claims/ExpensePage'
import { TravelPage } from './pages/claims/TravelPage'
import { AdvancePage } from './pages/claims/AdvancePage'
import { ReimbursementPage } from './pages/claims/ReimbursementPage'
import { AllocationsPage } from './pages/people/AllocationsPage'
import { TimesheetsPage } from './pages/people/TimesheetsPage'
import { EmployeeCostPage } from './pages/people/EmployeeCostPage'
import { ProjectFinancePage } from './pages/reports/ProjectFinancePage'
import { VendorSummaryPage } from './pages/reports/VendorSummaryPage'
import { ApprovalsPage } from './pages/ApprovalsPage'
import { ApprovalLevelsPage } from './pages/setup/ApprovalLevelsPage'
import { CreditNotesPage } from './pages/sales/CreditNotesPage'
import { TenantsPage } from './pages/platform/TenantsPage'
import { RegistersPage } from './pages/reports/RegistersPage'
import { StatementPage } from './pages/reports/StatementPage'
import { TaxSummaryPage } from './pages/reports/TaxSummaryPage'
import { EmployeeClaimsPage } from './pages/reports/EmployeeClaimsPage'
import { MessageLogPage } from './pages/setup/MessageLogPage'
import { MessagingPage } from './pages/setup/MessagingPage'
import { CreditNotePage } from './pages/sales/CreditNotePage'
import { DayBookPage } from './pages/finance/DayBookPage'
import { LedgerPage } from './pages/finance/LedgerPage'
import { TrialBalancePage } from './pages/finance/TrialBalancePage'
import { BalanceSheetPage, CashFlowPage, ProfitLossPage } from './pages/finance/StatementsPages'
import { VouchersPage } from './pages/finance/VouchersPage'
import { VoucherPage } from './pages/finance/VoucherPage'
import { VoucherPrintPage } from './pages/finance/VoucherPrintPage'
import { ChartOfAccountsPage } from './pages/finance/ChartOfAccountsPage'
import { PostingRulesPage } from './pages/finance/PostingRulesPage'
import { ReconciliationPage } from './pages/finance/ReconciliationPage'
import { FinancialYearsPage } from './pages/finance/FinancialYearsPage'

const queryClient = new QueryClient({ defaultOptions: { queries: { retry: 1, refetchOnWindowFocus: false } } })

function RequireAuth({ children }: { children: ReactNode }) {
  const { user, ready } = useAuth()
  const location = useLocation()
  if (!ready) return null
  return user ? children : <Navigate to="/login" replace state={{ from: location.pathname }} />
}

/** Platform operators land on tenant management; everyone else on their dashboard. */
function Home() {
  const { user } = useAuth()
  return user?.isPlatformAdmin ? <TenantsPage /> : <DashboardPage />
}

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <QueryClientProvider client={queryClient}>
      <AuthProvider>
        <BrowserRouter>
          <Routes>
            <Route path="/login" element={<LoginPage />} />
            <Route path="/forgot-password" element={<ForgotPasswordPage />} />
            <Route path="/reset-password" element={<ResetPasswordPage />} />
            <Route path="/signup" element={<SignupPage />} />
            <Route path="/signup/verify" element={<VerifySignupPage />} />
            <Route element={<RequireAuth><AppShell /></RequireAuth>}>
              <Route index element={<Home />} />
              <Route path="account" element={<AccountPage />} />
              <Route path="platform/tenants" element={<TenantsPage />} />
              <Route path="platform/plans" element={<PlansPage />} />
              <Route path="setup/subscription" element={<SubscriptionPage />} />
              <Route path="accounting/mappings" element={<MappingsPage />} />
              <Route path="accounting/exports" element={<ExportsPage />} />
              <Route path="setup/emails" element={<MessageLogPage />} />
              <Route path="setup/messaging" element={<MessagingPage />} />
              <Route path="companies" element={<CompaniesPage />} />
              <Route path="companies/:id" element={<CompanyDetailPage />} />
              <Route path="setup/users" element={<UsersPage />} />
              <Route path="setup/roles" element={<RolesPage />} />
              <Route path="setup/numbering" element={<NumberingPage />} />
              <Route path="setup/audit" element={<AuditPage />} />
              <Route path="masters/:key" element={<MasterRoute />} />
              <Route path="store/documents" element={<StockDocumentsPage />} />
              <Route path="store/documents/new" element={<StockDocumentPage />} />
              <Route path="store/documents/:id" element={<StockDocumentPage />} />
              <Route path="store/documents/:id/print" element={<StockDocumentPrintPage />} />
              <Route path="store/stock" element={<StockPage />} />
              <Route path="store/ledger" element={<StockLedgerPage />} />
              <Route path="sales/quotes" element={<QuotesPage />} />
              <Route path="sales/quotes/new" element={<QuotePage />} />
              <Route path="sales/quotes/:id" element={<QuotePage />} />
              <Route path="sales/quotes/:id/print" element={<QuotePrintPage />} />
              <Route path="sales/orders" element={<OrdersPage />} />
              <Route path="sales/orders/new" element={<OrderPage />} />
              <Route path="sales/orders/:id" element={<OrderPage />} />
              <Route path="sales/orders/:id/print" element={<OrderPrintPage />} />
              <Route path="sales/challans" element={<ChallansPage />} />
              <Route path="sales/challans/new" element={<ChallanPage />} />
              <Route path="sales/challans/:id" element={<ChallanPage />} />
              <Route path="sales/challans/:id/print" element={<ChallanPrintPage />} />
              <Route path="sales/eway-bills" element={<EwayBillsPage />} />
              <Route path="sales/eway-bills/:id" element={<EwayBillPage />} />
              <Route path="sales/invoices" element={<InvoicesPage />} />
              <Route path="sales/recurring" element={<RecurringInvoicesPage />} />
              <Route path="reports/schedules" element={<ReportSchedulesPage />} />
              <Route path="sales/invoices/new" element={<InvoicePage />} />
              <Route path="sales/invoices/:id" element={<InvoicePage />} />
              <Route path="sales/invoices/:id/print" element={<InvoicePrintPage />} />
              <Route path="sales/credit-notes" element={<CreditNotesPage />} />
              <Route path="sales/credit-notes/new" element={<CreditNotePage />} />
              <Route path="sales/credit-notes/:id" element={<CreditNotePage />} />
              <Route path="sales/credit-notes/:id/print" element={<CreditNotePrintPage />} />
              <Route path="sales/receipts" element={<ReceiptsPage />} />
              <Route path="sales/receipts/new" element={<ReceiptPage />} />
              <Route path="sales/receipts/:id" element={<ReceiptPage />} />
              <Route path="sales/receipts/:id/print" element={<ReceiptPrintPage />} />
              <Route path="sales/receivables" element={<ReceivablesPage />} />
              <Route path="approvals" element={<ApprovalsPage />} />
              <Route path="setup/approvals" element={<ApprovalLevelsPage />} />
              <Route path="expenses" element={<ClaimsPage kind={claimKinds.expenses} />} />
              <Route path="expenses/new" element={<ExpensePage />} />
              <Route path="expenses/:id" element={<ExpensePage />} />
              <Route path="expenses/:id/print" element={<ExpensePrintPage />} />
              <Route path="travel" element={<ClaimsPage kind={claimKinds.travel} />} />
              <Route path="travel/new" element={<TravelPage />} />
              <Route path="travel/:id" element={<TravelPage />} />
              <Route path="travel/:id/print" element={<TravelPrintPage />} />
              <Route path="advances" element={<ClaimsPage kind={claimKinds.advances} />} />
              <Route path="advances/new" element={<AdvancePage />} />
              <Route path="advances/:id" element={<AdvancePage />} />
              <Route path="advances/:id/print" element={<AdvancePrintPage />} />
              <Route path="reimbursements" element={<ClaimsPage kind={claimKinds.reimbursements} />} />
              <Route path="reimbursements/:id" element={<ReimbursementPage />} />
              <Route path="reimbursements/:id/print" element={<ReimbursementPrintPage />} />
              <Route path="people/allocations" element={<AllocationsPage />} />
              <Route path="people/timesheets" element={<TimesheetsPage />} />
              <Route path="people/cost" element={<EmployeeCostPage />} />
              <Route path="reports" element={<ReportsCenterPage />} />
              <Route path="reports/projects" element={<ProjectFinancePage />} />
              <Route path="reports/vendors" element={<VendorSummaryPage />} />
              <Route path="reports/registers" element={<RegistersPage />} />
              <Route path="reports/statements" element={<StatementPage />} />
              <Route path="reports/tax" element={<TaxSummaryPage />} />
              <Route path="reports/claims" element={<EmployeeClaimsPage />} />
              <Route path="finance/day-book" element={<DayBookPage />} />
              <Route path="finance/ledgers" element={<LedgerPage />} />
              <Route path="finance/trial-balance" element={<TrialBalancePage />} />
              <Route path="finance/profit-loss" element={<ProfitLossPage />} />
              <Route path="finance/balance-sheet" element={<BalanceSheetPage />} />
              <Route path="finance/cash-flow" element={<CashFlowPage />} />
              <Route path="finance/vouchers" element={<VouchersPage />} />
              <Route path="finance/vouchers/new" element={<VoucherPage />} />
              <Route path="finance/vouchers/:id" element={<VoucherPage />} />
              <Route path="finance/vouchers/:id/print" element={<VoucherPrintPage />} />
              <Route path="finance/accounts" element={<ChartOfAccountsPage />} />
              <Route path="finance/posting-rules" element={<PostingRulesPage />} />
              <Route path="finance/reconciliation" element={<ReconciliationPage />} />
              <Route path="finance/years" element={<FinancialYearsPage />} />
            </Route>
            <Route path="*" element={<Navigate to="/" replace />} />
          </Routes>
        </BrowserRouter>
      </AuthProvider>
    </QueryClientProvider>
  </StrictMode>,
)
