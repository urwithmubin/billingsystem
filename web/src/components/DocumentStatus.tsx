/** Workflow states shared by store, sales and expense documents (same numbers in the API). */
export const documentStatuses: Record<number, { label: string; tone: string }> = {
  1: { label: 'Draft', tone: 'bg-slate-100 text-slate-700 ring-slate-200' },
  2: { label: 'Submitted', tone: 'bg-amber-50 text-amber-800 ring-amber-200' },
  3: { label: 'Approved', tone: 'bg-sky-50 text-sky-800 ring-sky-200' },
  4: { label: 'Posted', tone: 'bg-green-50 text-green-700 ring-green-200' },
  5: { label: 'Cancelled', tone: 'bg-red-50 text-red-700 ring-red-200' },
}

export function DocumentStatus({ status, labels = documentStatuses }: { status: number; labels?: Record<number, { label: string; tone: string }> }) {
  const s = labels[status]
  return <span className={`inline-flex rounded-full px-2 py-0.5 text-xs font-medium whitespace-nowrap ring-1 ${s?.tone ?? ''}`}>{s?.label ?? status}</span>
}
