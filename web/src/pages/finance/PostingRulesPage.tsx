import { useState } from 'react'
import { api, json } from '../../lib/api'
import { useAccess } from '../../lib/access'
import { useList } from '../../lib/options'
import { useSave } from '../../lib/useSave'
import { Alert, Button, Card, Notice, PageHeader, PageState, Select, Tabs } from '../../components/ui'
import { payoutModes } from '../claims/claimTypes'
import { AccountOptions, ReportTable } from './FinanceParts'
import { problemOf, useChart, useFinance, type Account } from './financeTypes'

type Rule = { kind: string; key: string; companyId: string | null; accountId: string | null }
type Rules = { rules: Rule[]; paymentModes: { key: string; name: string }[]; expenseCategories: { key: string; name: string }[]; cashAccountId: string; bankAccountId: string }

const idOf = (r: Pick<Rule, 'kind' | 'key' | 'companyId'>) => `${r.kind}|${r.key}|${r.companyId ?? ''}`

/** Which account each payment mode and expense category posts to. */
export function PostingRulesPage() {
  const { can } = useAccess()
  const chart = useChart()
  const data = useFinance<Rules>('/posting-rules')
  const companies = useList('/companies')
  const [company, setCompany] = useState('')
  const [edits, setEdits] = useState<Record<string, Rule>>({})
  const [saved, setSaved] = useState(false)
  const save = useSave(() => api<void>('/finance/posting-rules', json(Object.values(edits), 'PUT')), [['finance']], () => { setEdits({}); setSaved(true) })
  if (!data.data || !chart.data) return <PageState error={(data.isError && problemOf(data.error)) || (chart.isError && problemOf(chart.error))} />

  const { rules, paymentModes, expenseCategories, cashAccountId, bankAccountId } = data.data
  const manage = can('finance.accounts.manage')
  const changed = Object.keys(edits).length
  const companyId = company || null
  const name = (id: string) => chart.data.accounts.find((a) => a.id === id)?.name
  const find = (kind: string, key: string, companyId: string | null) => {
    const id = idOf({ kind, key, companyId })
    return edits[id] ? edits[id].accountId : rules.find((r) => idOf(r) === id)?.accountId ?? null
  }
  const edit = (kind: string, key: string, companyId: string | null, accountId: string) => {
    setSaved(false)
    setEdits((e) => ({ ...e, [idOf({ kind, key, companyId })]: { kind, key, companyId, accountId: accountId || null } }))
  }
  const money = (kind: string, key: string, label: string) => {
    const usual = (companyId && find(kind, key, null)) || (key === '1' ? cashAccountId : bankAccountId)
    return (
      <Select aria-label={label} disabled={!manage} value={find(kind, key, companyId) ?? ''} onChange={(e) => edit(kind, key, companyId, e.target.value)}>
        <option value="">{companyId ? `As for all companies (${name(usual)})` : `Usual (${name(usual)})`}</option>
        <AccountOptions chart={chart.data} include={(a: Account) => a.isMoney && a.status === 1 && (!a.bankCompanyId || a.bankCompanyId === companyId || companies.length === 1)} />
      </Select>
    )
  }
  const problem = save.problem && (save.problem.errors ? Object.values(save.problem.errors).flat().join(' ') : save.problem.title)

  return (
    <div className="space-y-6">
      <PageHeader title="Posting rules" subtitle="Which account your invoices, bills and payments post to."
        actions={manage && <Button disabled={!changed || save.isPending} onClick={() => save.mutate(undefined)}>{changed ? `Save ${changed} change${changed === 1 ? '' : 's'}` : 'Save'}</Button>} />
      <Notice tone="warn">A change applies to every document, past ones too, so figures of earlier periods can move between accounts.</Notice>
      {problem && <Alert>{problem}</Alert>}
      {saved && <Notice tone="good">Posting rules saved.</Notice>}
      {companies.length > 1 && <Tabs label="Company" value={company} onChange={setCompany} items={[['', 'All companies'], ...companies.map((c) => [c.id, c.legalName ?? c.code] as const)]} />}
      <Card title="Cash and bank">
        <ReportTable head={<tr><th scope="col" className="py-2.5 pr-3 pl-5">Payment mode</th><th scope="col" className="px-3 py-2.5">Money received goes to</th><th scope="col" className="py-2.5 pr-5 pl-3">Money paid comes from</th></tr>}>
          <tbody className="divide-y divide-rule">
            {paymentModes.map((m) => {
              const label = payoutModes[Number(m.key)] ?? m.name
              return (
                <tr key={m.key}>
                  <th scope="row" className="py-2 pr-3 pl-5 text-left font-medium text-ink">{label}</th>
                  <td className="min-w-56 px-3 py-1.5">{money('money-in', m.key, `Account for money received by ${label}`)}</td>
                  <td className="min-w-56 py-1.5 pr-5 pl-3">{money('money-out', m.key, `Account for money paid by ${label}`)}</td>
                </tr>
              )
            })}
          </tbody>
        </ReportTable>
      </Card>
      {!company && (
        <Card title="Expense categories">
          <ReportTable head={<tr><th scope="col" className="py-2.5 pr-3 pl-5">Category</th><th scope="col" className="py-2.5 pr-5 pl-3">Account</th></tr>}>
            <tbody className="divide-y divide-rule">
              {expenseCategories.map((c) => (
                <tr key={c.key}>
                  <th scope="row" className="py-2 pr-3 pl-5 text-left font-medium text-ink">{c.name}</th>
                  <td className="w-2/3 min-w-56 py-1.5 pr-5 pl-3">
                    <Select aria-label={`Account for ${c.name}`} disabled={!manage} value={find('expense-category', c.key, null) ?? ''} onChange={(e) => edit('expense-category', c.key, null, e.target.value)}>
                      <option value="" disabled>Select…</option>
                      <AccountOptions chart={chart.data} include={(a) => !a.isMoney && !a.partyKind && a.status === 1 && (a.nature === 5 || a.nature === 1)} />
                    </Select>
                  </td>
                </tr>
              ))}
              {expenseCategories.length === 0 && <tr><td colSpan={2} className="px-5 py-6 text-muted">No expense categories yet.</td></tr>}
            </tbody>
          </ReportTable>
        </Card>
      )}
    </div>
  )
}
