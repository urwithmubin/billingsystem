import { useDeferredValue, useState } from 'react'
import { useNavigate } from 'react-router-dom'
import type { Paged } from '../../lib/types'
import { useAccess } from '../../lib/access'
import { count, date, money } from '../../lib/format'
import { useUrlFilters } from '../../components/ListFilters'
import { DataTable, Pager } from '../../components/DataTable'
import { DocumentStatus } from '../../components/DocumentStatus'
import { Alert, Button, ListCard, PageHeader, SearchInput, Select, StatusTabs } from '../../components/ui'
import { problemOf, useFinance, voucherStatuses, voucherTypes, type VoucherType } from './financeTypes'

type Row = { id: string; voucherType: VoucherType; voucherNo: string | null; voucherDate: string; companyName: string; reference: string | null; narration: string | null; total: number; status: number }

export function VouchersPage() {
  const navigate = useNavigate()
  const { can } = useAccess()
  const [page, setPage] = useState(1)
  const filters = useUrlFilters(() => setPage(1))
  const [search, setSearch] = useState('')
  const term = useDeferredValue(search)
  const query = new URLSearchParams({ search: term, page: String(page), pageSize: '25' })
  for (const key of ['type', 'status']) if (filters.get(key)) query.set(key, filters.get(key))
  const rows = useFinance<Paged<Row>>(`/vouchers?${query}`)
  const type = filters.get('type')
  const add = can('finance.vouchers.manage') && <Button icon="plus" onClick={() => navigate(`/finance/vouchers/new${type ? `?type=${type}` : ''}`)}>New voucher</Button>

  return (
    <div className="space-y-6">
      <PageHeader title="Vouchers" subtitle="Entries made by hand. Invoices, bills, receipts, payments and stock reach the books by themselves and need no voucher." actions={add} />
      <ListCard
        tabs={<StatusTabs labels={voucherStatuses} value={filters.get('status')} onChange={(v) => filters.set('status', v)} />}
        search={<SearchInput placeholder="Number, reference or narration" value={search} onChange={(e) => { setSearch(e.target.value); setPage(1) }} />}
        filters={
          <Select aria-label="Voucher type" className="w-full sm:w-44" value={type} onChange={(e) => filters.set('type', e.target.value)}>
            <option value="">All types</option>
            {Object.entries(voucherTypes).map(([k, t]) => <option key={k} value={k}>{t.label}</option>)}
          </Select>
        }
        count={rows.data ? count(rows.data.total, 'voucher') : ''}
      >
        {rows.isError ? <Alert>{problemOf(rows.error)}</Alert> : (
          <DataTable rows={rows.data?.items} loading={rows.isLoading} onRowClick={(r) => navigate(`/finance/vouchers/${r.id}`)}
            empty={term || type || filters.get('status') ? 'No vouchers match.' : 'No vouchers yet. Start with an opening balance voucher if you kept books before.'}
            columns={[
              { header: 'Number', cell: (r) => <span className="font-medium whitespace-nowrap text-accent-700">{r.voucherNo ?? 'Draft'}</span> },
              { header: 'Date', cell: (r) => date(r.voucherDate), className: 'whitespace-nowrap' },
              { header: 'Type', cell: (r) => voucherTypes[r.voucherType].label, className: 'whitespace-nowrap' },
              { header: 'Narration', cell: (r) => r.narration ?? r.reference ?? '–', className: 'hidden md:table-cell' },
              { header: 'Company', cell: (r) => r.companyName, className: 'hidden xl:table-cell' },
              { header: 'Amount', cell: (r) => money(r.total), className: 'text-right' },
              { header: 'Status', cell: (r) => <DocumentStatus status={r.status} labels={voucherStatuses} /> },
            ]} />
        )}
        {rows.data && <Pager page={page} pageSize={rows.data.pageSize} total={rows.data.total} onPage={setPage} />}
      </ListCard>
    </div>
  )
}
