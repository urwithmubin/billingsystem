import { Card } from '../../components/ui'
import { DocumentStatus } from '../../components/DocumentStatus'
import { date } from '../../lib/format'
import { subscriptionStates, useSubscription, type Usage } from '../../lib/subscription'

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
        <p className="mt-1 text-sm text-slate-500">Your plan decides which modules appear and how much you can add. Contact your provider to change it.</p>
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
    </div>
  )
}
