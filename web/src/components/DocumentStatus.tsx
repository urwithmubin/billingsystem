import { Badge, type Tone } from './ui'
/** Workflow states shared by store, sales and expense documents (same numbers in the API). */
export const documentStatuses: Record<number, { label: string; tone: Tone }> = {
  1: { label: 'Draft', tone: 'neutral' },
  2: { label: 'Submitted', tone: 'warn' },
  3: { label: 'Approved', tone: 'info' },
  4: { label: 'Posted', tone: 'good' },
  5: { label: 'Cancelled', tone: 'bad' },
}

export function DocumentStatus({ status, labels = documentStatuses }: { status: number; labels?: Record<number, { label: string; tone: Tone }> }) {
  const s = labels[status]
  return <Badge tone={s?.tone}>{s?.label ?? status}</Badge>
}
