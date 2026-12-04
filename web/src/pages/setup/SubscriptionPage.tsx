import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { Alert, Button, Card, Field, Input, Modal } from '../../components/ui'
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
        <span className="text-slate-700">{item.label}</span>
        <span className="tabular-nums text-slate-900">
          <strong>{fmt(item.used)}</strong>{item.limit != null ? ` of ${fmt(item.limit)}` : ''} {item.unit}
        </span>
      </div>
      <div className="mt-1.5 h-2 overflow-hidden rounded-full bg-slate-100" aria-hidden>
        {item.limit != null && (
          <div className={`h-full rounded-full ${full ? 'bg-red-600' : near ? 'bg-amber-500' : 'bg-brand-600'}`} style={{ width: `${Math.max(share * 100, 1)}%` }} />
        )}
      </div>
      <p className={`mt-1 text-xs ${full ? 'text-red-700' : 'text-slate-500'}`}>
        {item.limit == null ? 'No limit on your plan' : full ? 'Limit reached: new ones are blocked until you upgrade' : `${fmt(item.limit - item.used)} left`}
      </p>
    </div>
  )
}

/** The tenant's plan, what it includes and how much of each limit is used (PRD section 42). */
export function SubscriptionPage() {
  const { data, isLoading } = useSubscription()
  if (isLoading || !data) return <p className="text-sm text-slate-500">Loading…</p>
  const unlimited = data.state === 0

  return (
    <div className="space-y-6">
      <div>
        <h1 className="text-2xl font-semibold text-slate-900">Subscription & usage</h1>
        <p className="mt-1 text-sm text-slate-500">Your plan decides which modules appear and how much you can add. Ask for another plan below.</p>
      </div>

      <div className="grid gap-6 lg:grid-cols-[320px_1fr]">
        <Card title="Plan">
          <dl className="space-y-3 text-sm">
            <div className="flex items-center justify-between gap-2">
              <dt className="text-slate-500">Plan</dt>
              <dd className="font-semibold text-slate-900">{data.planName ?? 'Unlimited'}</dd>
            </div>
            <div className="flex items-center justify-between gap-2">
              <dt className="text-slate-500">Status</dt>
              <dd><DocumentStatus status={data.state} labels={subscriptionStates} /></dd>
            </div>
            {data.endsOn && (
              <div className="flex items-center justify-between gap-2">
                <dt className="text-slate-500">{data.state >= 3 ? 'Ended on' : 'Renews or ends on'}</dt>
                <dd className="text-slate-900">{date(data.endsOn)}</dd>
              </div>
            )}
            {data.graceEndsOn && data.state !== 4 && (
              <div className="flex items-center justify-between gap-2">
                <dt className="text-slate-500">Read-only from</dt>
                <dd className="text-slate-900">{date(data.graceEndsOn)}</dd>
              </div>
            )}
          </dl>
          {data.state === 4 && <p className="mt-4 rounded-md bg-red-50 px-3 py-2 text-sm text-red-800">You can still sign in, view and export everything. Changes are blocked until the plan is renewed.</p>}
          <h3 className="mt-5 mb-2 text-xs font-medium tracking-wide text-slate-500 uppercase">Modules</h3>
          <ul className="space-y-1.5 text-sm">
            {data.features.map((f) => (
              <li key={f.code} className="flex items-center gap-2">
                <span aria-hidden className={f.included ? 'text-green-600' : 'text-slate-300'}>{f.included ? '✓' : '✕'}</span>
                <span className={f.included ? 'text-slate-800' : 'text-slate-400'}>{f.name}</span>
                {!f.included && <span className="sr-only">(not included)</span>}
              </li>
            ))}
          </ul>
        </Card>

        <Card title="Usage">
          {unlimited && <p className="mb-4 text-sm text-slate-500">This workspace has no plan limits.</p>}
          {data.usage.length === 0
            ? <p className="text-sm text-slate-500">Only administrators can see usage.</p>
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
        <div className="mb-4 flex flex-wrap items-center justify-between gap-3 rounded-md border border-amber-200 bg-amber-50 px-3 py-2 text-sm text-amber-900">
          <span>You asked for the <strong>{waiting.planName}</strong> plan on {date(waiting.createdAt.slice(0, 10))}. We will e-mail {waiting.requestedByEmail} once it is decided.</span>
          <Button variant="secondary" disabled={cancel.isPending} onClick={() => cancel.mutate(waiting.id)}>Cancel request</Button>
        </div>
      )}
      {!waiting && latest && latest.status === 3 && (
        <p className="mb-4 rounded-md bg-slate-50 px-3 py-2 text-sm text-slate-700">
          Your request for {latest.planName} was declined{latest.decisionNote ? `: ${latest.decisionNote}` : '.'}
        </p>
      )}
      <div className="-mx-5 overflow-x-auto">
        <table className="w-full text-left text-sm">
          <thead className="bg-slate-50 text-xs tracking-wide text-slate-500 uppercase">
            <tr>
              <th className="px-5 py-2.5 font-medium" />
              {plans.data.map((p) => (
                <th key={p.id} className="px-5 py-2.5 font-medium">
                  <span className="text-sm text-slate-900 normal-case">{p.name}</span>
                  {p.current && <span className="ml-2 rounded-full bg-brand-50 px-2 py-0.5 text-[10px] text-brand-700">Current</span>}
                </th>
              ))}
            </tr>
          </thead>
          <tbody className="divide-y divide-slate-100">
            {planFeatures.map((f) => (
              <tr key={f.code}>
                <td className="px-5 py-2 text-slate-600">{f.name}</td>
                {plans.data.map((p) => <td key={p.id} className="px-5 py-2">{p.features.includes(f.code) ? <span className="text-green-700">✓</span> : <span className="text-slate-300">–</span>}</td>)}
              </tr>
            ))}
            {([['Users', 'maxUsers', ''], ['Companies', 'maxCompanies', ''], ['Projects', 'maxProjects', ''], ['Storage', 'maxStorageMb', ' MB'], ['Invoices a month', 'maxInvoicesPerMonth', '']] as const).map(([label, key, unit]) => (
              <tr key={key}>
                <td className="px-5 py-2 text-slate-600">{label}</td>
                {plans.data.map((p) => <td key={p.id} className="px-5 py-2 tabular-nums text-slate-900">{limit(p[key], unit)}</td>)}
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
          <p className="text-sm text-slate-600">
            We will review the request and e-mail you once it is approved. Your data stays as it is; only the modules and limits change.
          </p>
          <Field label="Note (optional)" hint="Anything we should know, such as billing details or a start date.">
            <Input maxLength={1000} value={note} onChange={(e) => setNote(e.target.value)} />
          </Field>
          {ask.problem && <Alert>{ask.problem.errors ? Object.values(ask.problem.errors).flat().join(' ') : ask.problem.title}</Alert>}
          <div className="flex justify-end"><Button disabled={ask.isPending} onClick={() => ask.mutate(undefined)}>Send request</Button></div>
        </div>
      </Modal>
    </Card>
  )
}
