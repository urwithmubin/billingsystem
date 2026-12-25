import { money } from '../lib/format'
import { SettlementStrip, cx, type Segment } from './ui'

/** Receivables by age: the settlement strip with its exact figures underneath. */
export function AgeingSplit({ segments }: { segments: Segment[] }) {
  return (
    <div className="space-y-4">
      <SettlementStrip label="Receivables by age" segments={segments} />
      <dl className="divide-y divide-rule text-sm">
        {segments.map((s) => (
          <div key={s.label} className="flex items-center justify-between gap-4 py-2">
            <dt className="flex items-center gap-2.5 text-ink-2"><span aria-hidden className={cx('h-3 w-1 rounded-sm', s.fill)} />{s.label}</dt>
            <dd className="font-medium tabular-nums">₹{money(s.value)}</dd>
          </div>
        ))}
      </dl>
    </div>
  )
}
