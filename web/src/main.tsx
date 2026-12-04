import { StrictMode, type ReactNode } from 'react'
import { createRoot } from 'react-dom/client'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { BrowserRouter, Navigate, Route, Routes, useLocation } from 'react-router-dom'
import './index.css'
import { AuthProvider, useAuth } from './lib/auth'
import { AppShell } from './components/AppShell'
import { LoginPage } from './pages/LoginPage'
import { DashboardPage } from './pages/DashboardPage'
import { CompaniesPage } from './pages/CompaniesPage'
import { CompanyDetailPage } from './pages/CompanyDetailPage'
import { UsersPage } from './pages/setup/UsersPage'
import { RolesPage } from './pages/setup/RolesPage'
import { NumberingPage } from './pages/setup/NumberingPage'
import { AuditPage } from './pages/setup/AuditPage'
import { MasterRoute } from './pages/masters/MasterRoute'
import { StockDocumentsPage } from './pages/store/StockDocumentsPage'
import { StockDocumentPage } from './pages/store/StockDocumentPage'
import { StockPage } from './pages/store/StockPage'
import { StockLedgerPage } from './pages/store/StockLedgerPage'
import { InvoicesPage } from './pages/sales/InvoicesPage'
import { InvoicePage } from './pages/sales/InvoicePage'
import { InvoicePrintPage } from './pages/sales/InvoicePrintPage'
import { OrdersPage } from './pages/sales/OrdersPage'
import { ReceiptsPage } from './pages/sales/ReceiptsPage'
import { ReceiptPage } from './pages/sales/ReceiptPage'
import { ReceivablesPage } from './pages/sales/ReceivablesPage'
import { ApprovalsPage } from './pages/ApprovalsPage'
import { ApprovalLevelsPage } from './pages/setup/ApprovalLevelsPage'

const queryClient = new QueryClient({ defaultOptions: { queries: { retry: 1, refetchOnWindowFocus: false } } })

function RequireAuth({ children }: { children: ReactNode }) {
  const { user, ready } = useAuth()
  const location = useLocation()
  if (!ready) return null
  return user ? children : <Navigate to="/login" replace state={{ from: location.pathname }} />
}

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <QueryClientProvider client={queryClient}>
      <AuthProvider>
        <BrowserRouter>
          <Routes>
            <Route path="/login" element={<LoginPage />} />
            <Route element={<RequireAuth><AppShell /></RequireAuth>}>
              <Route index element={<DashboardPage />} />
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
              <Route path="store/stock" element={<StockPage />} />
              <Route path="store/ledger" element={<StockLedgerPage />} />
              <Route path="sales/orders" element={<OrdersPage />} />
              <Route path="sales/invoices" element={<InvoicesPage />} />
              <Route path="sales/invoices/new" element={<InvoicePage />} />
              <Route path="sales/invoices/:id" element={<InvoicePage />} />
              <Route path="sales/invoices/:id/print" element={<InvoicePrintPage />} />
              <Route path="sales/receipts" element={<ReceiptsPage />} />
              <Route path="sales/receipts/new" element={<ReceiptPage />} />
              <Route path="sales/receipts/:id" element={<ReceiptPage />} />
              <Route path="sales/receivables" element={<ReceivablesPage />} />
              <Route path="approvals" element={<ApprovalsPage />} />
              <Route path="setup/approvals" element={<ApprovalLevelsPage />} />
            </Route>
            <Route path="*" element={<Navigate to="/" replace />} />
          </Routes>
        </BrowserRouter>
      </AuthProvider>
    </QueryClientProvider>
  </StrictMode>,
)
