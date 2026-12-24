import { money } from '../lib/format'
import { TotalRow } from './ui'

/** A line of a document's totals. Amounts taken off are shown with a minus sign. */
export function MoneyRow({ label, value, strong }: { label: string; value: number; strong?: boolean }) {
  return <TotalRow label={label} value={value < 0 ? `− ${money(-value)}` : money(value)} strong={strong} />
}
