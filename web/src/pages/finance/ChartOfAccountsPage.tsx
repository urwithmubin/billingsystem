import { useState, type FormEvent } from 'react'
import { Link } from 'react-router-dom'
import { api, json } from '../../lib/api'
import { useAccess } from '../../lib/access'
import { useSave } from '../../lib/useSave'
import { count } from '../../lib/format'
import { useUrlFilters } from '../../components/ListFilters'
import { Alert, Badge, Button, DialogFooter, Field, Input, ListCard, Modal, SearchInput, Select, Tabs, Textarea, fieldErrors } from '../../components/ui'
import { ReportHeader } from '../reports/ReportHeader'
import { Indented, ReportTable, SkeletonRows } from './FinanceParts'
import { drCr, ledgerLink, natures, problemOf, useFinance, type Account, type ChartOfAccounts, type Group } from './financeTypes'

/** Groups for a picker, indented by depth. */
const GroupOptions = ({ groups }: { groups: Group[] }) => Object.entries(natures).map(([n, label]) => (
  <optgroup key={n} label={label}>{groups.filter((g) => String(g.nature) === n).map((g) => <option key={g.id} value={g.id}>{'\u00a0\u00a0'.repeat(g.depth)}{g.name}</option>)}</optgroup>
))

export function ChartOfAccountsPage() {
  const { can } = useAccess()
  const filters = useUrlFilters()
  const manage = can('finance.accounts.manage')
  const [search, setSearch] = useState('')
  const [account, setAccount] = useState<Account | 'new' | null>(null)
  const [group, setGroup] = useState<Group | 'new' | null>(null)
  const data = useFinance<ChartOfAccounts>('/accounts?balances=true')
  const nature = filters.get('nature')
  const term = search.trim().toLowerCase()
  const accounts = data.data?.accounts.filter((a) => (!nature || String(a.nature) === nature) && (!term || `${a.code} ${a.name} ${a.groupName}`.toLowerCase().includes(term))) ?? []
  const groups = data.data?.groups.filter((g) => (!nature || String(g.nature) === nature) && (!term || accounts.some((a) => a.groupId === g.id))) ?? []

  return (
    <div className="space-y-6">
      <ReportHeader title="Chart of accounts" subtitle="Every account the books are kept in. Accounts marked automatic are filled by invoices, bills, payments and stock." path="/finance/accounts?balances=true" fileName="chart-of-accounts" endsToday>
        {manage && <><Button icon="plus" onClick={() => setAccount('new')}>New account</Button><Button variant="secondary" onClick={() => setGroup('new')}>New group</Button></>}
      </ReportHeader>
      <ListCard
        tabs={<Tabs label="Kind of account" value={nature} onChange={(v) => filters.set('nature', v)} items={[['', 'All'], ...Object.entries(natures)]} />}
        search={<SearchInput placeholder="Code, account or group" value={search} onChange={(e) => setSearch(e.target.value)} />}
        count={data.data ? count(accounts.length, 'account') : ''}
      >
        {data.isError ? <Alert>{problemOf(data.error)}</Alert> : (
          <ReportTable className="grouped" head={<tr><th scope="col" className="py-2.5 pr-3 pl-5">Account</th><th scope="col" className="hidden px-3 py-2.5 sm:table-cell">Code</th><th scope="col" className="px-3 py-2.5 text-right">Balance today</th>{manage && <th scope="col" className="w-20 py-2.5 pr-5 print:hidden"><span className="sr-only">Actions</span></th>}</tr>}>
            {data.isLoading && <SkeletonRows columns={4} rows={12} />}
            <tbody className="divide-y divide-rule">
              {groups.map((g) => [
                <tr key={g.id} className="bg-sunken">
                  <th scope="colgroup" colSpan={3} className="py-2 pr-3 pl-5 text-left font-semibold text-ink"><Indented depth={g.depth}>{g.name}</Indented></th>
                  {manage && <td className="py-1 pr-5 text-right print:hidden"><Button variant="ghost" className="px-2" aria-label={`Edit group ${g.name}`} onClick={() => setGroup(g)}>Edit</Button></td>}
                </tr>,
                ...accounts.filter((a) => a.groupId === g.id).map((a) => (
                  <tr key={a.id}>
                    <td className="py-2 pr-3 pl-5"><Indented depth={g.depth + 1}>
                      <span className="flex flex-wrap items-center gap-x-2 gap-y-1">
                        <Link className="link" to={ledgerLink(a.id, {})}>{a.name}</Link>
                        {a.postedByDocuments && <Badge>Automatic</Badge>}
                        {a.status === 2 && <Badge tone="warn">Inactive</Badge>}
                      </span>
                      {(a.bankLabel || a.description) && <span className="block text-xs text-muted">{[a.bankLabel, a.description].filter(Boolean).join('. ')}</span>}
                    </Indented></td>
                    <td className="hidden px-3 py-2 text-ink-2 sm:table-cell">{a.code}</td>
                    <td className="px-3 py-2 text-right whitespace-nowrap tabular-nums">{drCr(a.balance ?? 0)}</td>
                    {manage && <td className="py-1 pr-5 text-right print:hidden"><Button variant="ghost" className="px-2" aria-label={`Edit ${a.name}`} onClick={() => setAccount(a)}>Edit</Button></td>}
                  </tr>
                )),
              ])}
            </tbody>
          </ReportTable>
        )}
        {data.data && groups.length === 0 && <p className="py-8 text-center text-sm text-muted">No accounts match.</p>}
      </ListCard>
      {account && data.data && <AccountForm account={account === 'new' ? null : account} chart={data.data} onClose={() => setAccount(null)} />}
      {group && data.data && <GroupForm group={group === 'new' ? null : group} groups={data.data.groups} onClose={() => setGroup(null)} />}
    </div>
  )
}

type BankOption = { id: string; companyId: string; companyName: string; label: string }

function AccountForm({ account, chart, onClose }: { account: Account | null; chart: ChartOfAccounts; onClose: () => void }) {
  const [form, setForm] = useState({ code: account?.code ?? '', name: account?.name ?? '', groupId: account?.groupId ?? '', bankAccountId: account?.bankAccountId ?? '', description: account?.description ?? '', active: account?.status !== 2 })
  const banks = useFinance<BankOption[]>('/bank-options').data ?? []
  // Every account of the bank group and the groups under it is money, and so is cash; the API says which of the two.
  const bankGroup = chart.accounts.some((a) => a.groupId === form.groupId && a.isMoney) && chart.groups.find((g) => g.id === form.groupId)?.name.toLowerCase().includes('bank')
  const save = useSave(() => {
    const body = { code: form.code, name: form.name, groupId: form.groupId || null, bankAccountId: form.bankAccountId || null, description: form.description || null, status: form.active ? 1 : 2, rowVersion: account?.rowVersion }
    return account ? api(`/finance/accounts/${account.id}`, json(body, 'PUT')) : api('/finance/accounts', json(body))
  }, [['finance']], onClose)
  const remove = useSave(() => api(`/finance/accounts/${account!.id}`, { method: 'DELETE' }), [['finance']], onClose)
  const problem = remove.problem ?? save.problem
  const err = (f: string) => fieldErrors(save.problem?.errors, f)
  const submit = (e: FormEvent) => { e.preventDefault(); save.mutate(undefined) }
  return (
    <Modal title={account ? `Edit ${account.name}` : 'New account'} open sheet onClose={onClose}>
      <form onSubmit={submit} className="space-y-4">
        {problem && !problem.errors && <Alert>{problem.title}</Alert>}
        <div className="grid gap-4 sm:grid-cols-2">
          <Field label="Code" error={err('code')}><Input required maxLength={20} value={form.code} onChange={(e) => setForm({ ...form, code: e.target.value })} /></Field>
          <Field label="Name" error={err('name')}><Input required maxLength={150} value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} /></Field>
          <Field label="Group" error={err('groupId')} hint="Decides where it appears in the reports" className="sm:col-span-2">
            <Select required disabled={account?.postedByDocuments} value={form.groupId} onChange={(e) => setForm({ ...form, groupId: e.target.value, bankAccountId: '' })}>
              <option value="">Select…</option>
              <GroupOptions groups={chart.groups} />
            </Select>
          </Field>
          {(bankGroup || form.bankAccountId) && (
            <Field label="Company bank account" error={err('bankAccountId')} hint="The account at the bank that this ledger is for" className="sm:col-span-2">
              <Select value={form.bankAccountId} onChange={(e) => setForm({ ...form, bankAccountId: e.target.value })}>
                <option value="">Not linked</option>
                {banks.map((b) => <option key={b.id} value={b.id}>{b.companyName}: {b.label}</option>)}
              </Select>
            </Field>
          )}
          <Field label="Description" error={err('description')} className="sm:col-span-2"><Textarea maxLength={500} value={form.description} onChange={(e) => setForm({ ...form, description: e.target.value })} /></Field>
          <div>
            <label className="flex items-center gap-2 text-sm"><input type="checkbox" disabled={account?.postedByDocuments} checked={form.active} onChange={(e) => setForm({ ...form, active: e.target.checked })} /> Active</label>
            {err('status') && <p role="alert" className="mt-1 text-xs text-bad">{err('status')!.join(' ')}</p>}
          </div>
        </div>
        <DialogFooter>
          {account && !account.postedByDocuments && <Button type="button" variant="ghost" disabled={remove.isPending} onClick={() => window.confirm(`Delete ${account.name}?`) && remove.mutate(undefined)}>Delete</Button>}
          <Button type="button" variant="secondary" onClick={onClose}>Close</Button>
          <Button disabled={save.isPending}>Save</Button>
        </DialogFooter>
      </form>
    </Modal>
  )
}

function GroupForm({ group, groups, onClose }: { group: Group | null; groups: Group[]; onClose: () => void }) {
  const [form, setForm] = useState({ name: group?.name ?? '', parentId: group?.parentId ?? '' })
  const save = useSave(() => {
    const body = { name: form.name, parentId: form.parentId || '00000000-0000-0000-0000-000000000000', rowVersion: group?.rowVersion }
    return group ? api(`/finance/groups/${group.id}`, json(body, 'PUT')) : api('/finance/groups', json(body))
  }, [['finance']], onClose)
  const remove = useSave(() => api(`/finance/groups/${group!.id}`, { method: 'DELETE' }), [['finance']], onClose)
  const problem = remove.problem ?? save.problem
  return (
    <Modal title={group ? `Edit ${group.name}` : 'New group'} open sheet onClose={onClose}>
      <form onSubmit={(e) => { e.preventDefault(); save.mutate(undefined) }} className="space-y-4">
        {problem && !problem.errors && <Alert>{problem.title}</Alert>}
        <Field label="Name" error={fieldErrors(save.problem?.errors, 'name')}><Input required maxLength={150} value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} /></Field>
        {group?.isSystem ? <p className="text-sm text-muted">This is a standard group. It can be renamed, but it keeps its place because the reports are laid out by it.</p> : (
          <Field label="Under" error={fieldErrors(save.problem?.errors, 'parentId')}>
            <Select required value={form.parentId} onChange={(e) => setForm({ ...form, parentId: e.target.value })}>
              <option value="">Select…</option>
              <GroupOptions groups={groups.filter((g) => g.id !== group?.id && (!group || g.nature === group.nature))} />
            </Select>
          </Field>
        )}
        <DialogFooter>
          {group && !group.isSystem && <Button type="button" variant="ghost" disabled={remove.isPending} onClick={() => window.confirm(`Delete ${group.name}?`) && remove.mutate(undefined)}>Delete</Button>}
          <Button type="button" variant="secondary" onClick={onClose}>Close</Button>
          <Button disabled={save.isPending}>Save</Button>
        </DialogFooter>
      </form>
    </Modal>
  )
}
