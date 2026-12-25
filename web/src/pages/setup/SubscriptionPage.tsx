import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { Alert, Badge, Button, Card, DialogFooter, Field, Input, Modal, Notice, PageHeader } from '../../components/ui'
import { Icon } from '../../components/Icon'
import { DocumentStatus } from '../../components/DocumentStatus'
import { api, json } from '../../lib/api'
import { useAccess } from '../../lib/access'
import { date } from '../../lib/format'
import { useSave } from '../../lib/useSave'
import { planFeatures, subscriptionStates, useSubscription, type PlanOption, type UpgradeRequest, type Usage } from '../../lib/subscription'

function Meter({ item }: { item: Usage }) {
  const share = item.limit ? Math.min(1, item.used / item.limit) : 0
  const full = item.limit != null && item.used >= item.limit
  const near = !full && share >= 0.8
  const fmt = (v: number) => v.toLocaleString('en-IN')
  return (
    <div>
      <div className="flex items-baseline justify-between gap-2 text-sm">
        <span className="text-ink-2">{item.label}</span>
        <span className="tabular-nums text-ink">
          <strong>{fmt(item.used)}</strong>{item.limit != null ? ` of ${fmt(item.limit)}` : ''} {item.unit}
        </span>
      </div>
      <div className="mt-1.5 h-2 overflow-hidden rounded-full bg-well" aria-hidden>
        {item.limit != null && (
          <div className={`h-full rounded-full ${full ? 'bg-fill-bad' : near ? 'bg-fill-warn' : 'bg-accent-600'}`} style={{ width: `${Math.max(share * 100, 1)}%` }} />
        )}
      </div>
      <p className={`mt-1 text-xs ${full ? 'text-bad' : 'text-muted'}`}>
        {item.limit == null ? 'No limit on your plan' : full ? 'Limit reached: new ones are blocked until you upgrade' : `${fmt(item.limit - item.used)} left`}
      </p>
    </div>
  )
}

/** The tenant's plan, what it includes and how much of each limit is used (PRD section 42). */
export function SubscriptionPage() {
  const { data, isLoading } = useSubscription()
  if (isLoading || !data) return <p className="text-sm text-muted">Loading…</p>
  const unlimited = data.state === 0

  return (
    <div className="space-y-6">
      <PageHeader title="Subscription & usage" subtitle="Your plan decides which modules appear and how much you can add. Ask for another plan below." />

      <div className="grid gap-6 lg:grid-cols-[320px_1fr]">
        <Card title="Plan">
          <dl className="space-y-3 text-sm">
            <div className="flex items-center justify-between gap-2">
              <dt className="text-muted">Plan</dt>
              <dd className="font-semibold text-ink">{data.planName ?? 'Unlimited'}</dd>
            </div>
            <div className="flex items-center justify-between gap-2">
              <dt className="text-muted">Status</dt>
              <dd><DocumentStatus status={data.state} labels={subscriptionStates} /></dd>
            </div>
            {data.endsOn && (
              <div className="flex items-center justify-between gap-2">
                <dt className="text-muted">{data.state >= 3 ? 'Ended on' : 'Renews or ends on'}</dt>
                <dd className="text-ink">{date(data.endsOn)}</dd>
              </div>
            )}
            {data.graceEndsOn && data.state !== 4 && (
              <div className="flex items-center justify-between gap-2">
                <dt className="text-muted">Read-only from</dt>
                <dd className="text-ink">{date(data.graceEndsOn)}</dd>
              </div>
            )}
          </dl>
          {data.state === 4 && <div className="mt-4"><Alert>You can still sign in, view and export everything. Changes are blocked until the plan is renewed.</Alert></div>}
          <h3 className="mt-5 mb-2 text-sm font-semibold text-ink">Modules</h3>
          <ul className="space-y-1.5 text-sm">
            {data.features.map((f) => (
              <li key={f.code} className="flex items-center gap-2">
                <Icon name={f.included ? 'tick' : 'x'} className={`size-4 shrink-0 ${f.included ? 'text-good' : 'text-faint'}`} />
                <span className={f.included ? 'text-ink' : 'text-muted'}>{f.name}</span>
                {!f.included && <span className="sr-only">(not included)</span>}
              </li>
            ))}
          </ul>
        </Card>

        <Card title="Usage">
          {unlimited && <p className="mb-4 text-sm text-muted">This workspace has no plan limits.</p>}
          {data.usage.length === 0
            ? <p className="text-sm text-muted">Only administrators can see usage.</p>
            : <div className="grid gap-6 sm:grid-cols-2">{data.usage.map((u) => <Meter key={u.key} item={u} />)}</div>}
        </Card>
      </div>

      <ChangePlan />
    </div>
  )
}

const limit = (v: number | null, unit = '') => (v == null ? 'Unlimited' : `${v.toLocaleString('en-IN')}${unit}`)

/** Plan comparison and the request to move to another plan, approved by the provider. */
function ChangePlan() {
  const { can } = useAccess()
  const admin = can('setup.users.manage')
  const plans = useQuery({ queryKey: ['subscription-plans'], queryFn: () => api<PlanOption[]>('/subscription/plans') })
  const requests = useQuery({ queryKey: ['upgrade-requests'], queryFn: () => api<UpgradeRequest[]>('/subscription/upgrade-requests'), enabled: admin })
  const [picked, setPicked] = useState<PlanOption | null>(null)
  const [note, setNote] = useState('')
  const ask = useSave(() => api<UpgradeRequest>('/subscription/upgrade-requests', json({ planId: picked!.id, note: note || null })),
    [['upgrade-requests']], () => setPicked(null))
  const cancel = useSave((id: string) => api<void>(`/subscription/upgrade-requests/${id}/cancel`, { method: 'POST' }), [['upgrade-requests']])
  const waiting = requests.data?.find((r) => r.status === 1)
  const latest = requests.data?.[0]

  if (!plans.data) return null
  return (
    <Card title="Plans">
      {waiting && (
        <div className="mb-4"><Notice tone="warn" action={<Button variant="secondary" disabled={cancel.isPending} onClick={() => cancel.mutate(waiting.id)}>Cancel request</Button>}>
          You asked for the <strong>{waiting.planName}</strong> plan on {date(waiting.createdAt.slice(0, 10))}. We will e-mail {waiting.requestedByEmail} once it is decided.
        </Notice></div>
      )}
      {!waiting && latest && latest.status === 3 && (
        <div className="mb-4"><Notice>
          Your request for {latest.planName} was declined{latest.decisionNote ? `: ${latest.decisionNote}` : '.'}
        </Notice></div>
      )}
      <div className="relative -mx-5 overflow-x-auto first:-mt-5 last:-mb-5">
        <table className="w-full text-left text-sm">
          <thead className="table-head">
            <tr>
              <th className="px-5 py-2.5 font-medium" />
              {plans.data.map((p) => (
                <th key={p.id} className="px-5 py-2.5 font-medium">
                  <span className="text-sm text-ink normal-case">{p.name}</span>
                  {p.current && <span className="ml-2"><Badge tone="info">Current</Badge></span>}
                </th>
              ))}
            </tr>
          </thead>
          <tbody className="divide-y divide-rule">
            {planFeatures.map((f) => (
              <tr key={f.code}>
                <td className="px-5 py-2 text-ink-2">{f.name}</td>
                {plans.data.map((p) => <td key={p.id} className="px-5 py-2">{p.features.includes(f.code) ? <><Icon name="tick" className="size-4 text-good" /><span className="sr-only">Included</span></> : <span className="text-muted" aria-label="Not included">–</span>}</td>)}
              </tr>
            ))}
            {([['Users', 'maxUsers', ''], ['Companies', 'maxCompanies', ''], ['Projects', 'maxProjects', ''], ['Storage', 'maxStorageMb', ' MB'], ['Invoices a month', 'maxInvoicesPerMonth', '']] as const).map(([label, key, unit]) => (
              <tr key={key}>
                <td className="px-5 py-2 text-ink-2">{label}</td>
                {plans.data.map((p) => <td key={p.id} className="px-5 py-2 tabular-nums text-ink">{limit(p[key], unit)}</td>)}
              </tr>
            ))}
            {admin && (
              <tr>
                <td className="px-5 py-3" />
                {plans.data.map((p) => (
                  <td key={p.id} className="px-5 py-3">
                    {!p.current && p.code !== 'TRIAL' && (
                      <Button variant="secondary" disabled={!!waiting} onClick={() => { ask.setProblem(null); setNote(''); setPicked(p) }}>Ask for {p.name}</Button>
                    )}
                  </td>
                ))}
              </tr>
            )}
          </tbody>
        </table>
      </div>

      <Modal title={`Move to ${picked?.name ?? ''}`} open={picked !== null} onClose={() => setPicked(null)}>
        <div className="space-y-4">
          <p className="text-sm text-ink-2">
            We will review the request and e-mail you once it is approved. Your data stays as it is; only the modules and limits change.
          </p>
          <Field label="Note (optional)" hint="Anything we should know, such as billing details or a start date.">
            <Input maxLength={1000} value={note} onChange={(e) => setNote(e.target.value)} />
          </Field>
          {ask.problem && <Alert>{ask.problem.errors ? Object.values(ask.problem.errors).flat().join(' ') : ask.problem.title}</Alert>}
          <DialogFooter><Button disabled={ask.isPending} onClick={() => ask.mutate(undefined)}>Send request</Button></DialogFooter>
        </div>
      </Modal>
    </Card>
  )
}
