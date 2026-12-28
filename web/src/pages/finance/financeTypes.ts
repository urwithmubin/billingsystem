import { useQuery } from '@tanstack/react-query'
import { ApiError, api } from '../../lib/api'
import { money } from '../../lib/format'
import { useList } from '../../lib/options'
import type { useUrlFilters } from '../../components/ListFilters'
import type { Tone } from '../../components/ui'
import { sourceLinks } from '../accounting/accountingTypes'

export type Nature = 1 | 2 | 3 | 4 | 5
export const natures: Record<Nature, string> = { 1: 'Assets', 2: 'Liabilities', 3: 'Equity', 4: 'Income', 5: 'Expenses' }

export type PartyKind = 1 | 2 | 3
export const partyKinds: Record<PartyKind, { one: string; many: string; statement: string }> = {
  1: { one: 'customer', many: 'customers', statement: '' },
  2: { one: 'vendor', many: 'vendors', statement: 'vendor' },
  3: { one: 'employee', many: 'employees', statement: 'employee' },
}

export type Group = { id: string; name: string; nature: Nature; parentId: string | null; isSystem: boolean; depth: number; rowVersion: number }
export type Account = {
  id: string; code: string; name: string; groupId: string; groupName: string; nature: Nature; partyKind: PartyKind | null; isMoney: boolean; postedByDocuments: boolean
  bankAccountId: string | null; bankCompanyId: string | null; bankLabel: string | null; description: string | null; status: 1 | 2; balance: number | null; rowVersion: number
}
export type ChartOfAccounts = { groups: Group[]; accounts: Account[] }
export type PartyOption = { id: string; code: string; name: string }

export type VoucherType = 1 | 2 | 3 | 4 | 5
export const voucherTypes: Record<VoucherType, { label: string; hint: string }> = {
  1: { label: 'Journal', hint: 'For entries that move no money, such as salaries due, depreciation and corrections.' },
  2: { label: 'Payment', hint: 'Money paid out: credit the cash or bank account, debit what it was for.' },
  3: { label: 'Receipt', hint: 'Money received: debit the cash or bank account, credit where it came from.' },
  4: { label: 'Contra', hint: 'Money moved between your own cash and bank accounts.' },
  5: { label: 'Opening balance', hint: 'Balances at the start of a day, usually the first day of the year you start here. Reports from that day on open with them.' },
}
export const voucherStatuses: Record<number, { label: string; tone: Tone }> = {
  1: { label: 'Draft', tone: 'neutral' }, 2: { label: 'Posted', tone: 'good' }, 3: { label: 'Cancelled', tone: 'bad' },
}
export type VoucherLine = {
  lineNo: number; accountId: string; accountCode: string; accountName: string; partyId: string | null; partyName: string | null; projectId: string | null; projectCode: string | null
  debit: number; credit: number; narration: string | null
}
export type Voucher = {
  id: string; voucherType: VoucherType; voucherNo: string | null; voucherDate: string; companyId: string; companyName: string; reference: string | null; narration: string | null
  total: number; status: number; createdByName: string; createdAt: string; postedByName: string | null; postedAt: string | null; cancelledAt: string | null; cancelReason: string | null
  lines: VoucherLine[]; rowVersion: number
}

export type StatementRow = { kind: 'group' | 'account'; depth: number; accountId: string | null; name: string; amount: number; previous: number }
export type StatementSection = { key: string; title: string; rows: StatementRow[]; amount: number; previous: number }

/** The kinds of entry in the books, as the day book filters them. */
export const entryTypes = ['Sales', 'Credit note', 'Receipt', 'Purchase', 'Payment', 'Stock', 'Journal', 'Contra', 'Opening balance']

/** The page of the document behind an entry. */
export const documentLink = (sourceType: string, openId: string) => sourceLinks[sourceType]?.(openId)

/** Every query of the finance pages sits under one key, so that saving anything refreshes them all. */
export const useFinance = <T,>(path: string, enabled = true) => useQuery({ queryKey: ['finance', path], queryFn: () => api<T>(`/finance${path}`), enabled })

export const useChart = () => useFinance<ChartOfAccounts>('/accounts')

/** Debit-positive balance as "1,200.00 Dr". */
export const drCr = (v: number) => (v === 0 ? money(0) : `${money(Math.abs(v))} ${v > 0 ? 'Dr' : 'Cr'}`)

/** A figure in a statement: brackets for a negative one, as accounts are written. */
export const figure = (v: number) => (v < 0 ? `(${money(-v)})` : money(v))

/** What to show when a report cannot be loaded; a rejected period says why. */
export function problemOf(error: unknown) {
  if (!error) return undefined
  const problem = error instanceof ApiError ? error.problem : undefined
  if (error instanceof ApiError && error.status === 403) return 'You do not have permission to see the books. Ask an administrator for the Finance permission.'
  return (problem?.errors && Object.values(problem.errors).flat().join(' ')) || 'This report could not be loaded. Check your connection, then use Refresh at the top of the page.'
}

/** Address of an account's ledger, keeping the period and company of the report it is opened from. */
export function ledgerLink(accountId: string, scope: { from?: string; to?: string; companyId?: string; projectId?: string; partyId?: string }) {
  const q = new URLSearchParams({ accountId })
  for (const [k, v] of Object.entries(scope)) if (v) q.set(k, v)
  return `/finance/ledgers?${q}`
}

export type Filters = ReturnType<typeof useUrlFilters>

/** The query string of the filters that are set, for the API. */
export function queryOf(filters: Filters, keys: string[]) {
  const query = new URLSearchParams()
  for (const key of keys) if (filters.get(key)) query.set(key, filters.get(key))
  return query
}

/** The company and project filters in words, for a printed report. */
export function useScope(filters: Filters) {
  const companies = useList('/companies')
  const projects = useList('/projects', !!filters.get('projectId'))
  const project = projects.find((p) => p.id === filters.get('projectId'))
  return [companies.length > 1 && companies.find((c) => c.id === filters.get('companyId'))?.legalName, project && `Project ${project.code}, ${project.name}`].filter(Boolean).join('. ')
}
