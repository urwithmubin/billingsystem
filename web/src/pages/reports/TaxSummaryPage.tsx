import { useQuery } from '@tanstack/react-query'
import { api } from '../../lib/api'
import { money, today } from '../../lib/format'
import { useUrlFilters } from '../../components/ListFilters'
import { Card, Field, Input } from '../../components/ui'
import { ReportHeader, Totals } from './ReportHeader'

type Row = { section: string; code: string; name: string; rate: number; baseAmount: number; amount: number }

/** Tax additions and deductions for a period (PRD section 29): output GST, input GST and TDS both ways. */
export function TaxSummaryPage() {
  const filters = useUrlFilters()
  const query = new URLSearchParams()
  for (const key of ['from', 'to']) if (filters.get(key)) query.set(key, filters.get(key))
  const path = `/reports/tax-summary?${query}`
  const rows = useQuery({ queryKey: ['tax-summary', path], queryFn: () => api<Row[]>(path) })
  const sections = Object.entries(Object.groupBy(rows.data ?? [], (r) => r.section))
  const total = (prefix: string) => (rows.data ?? []).filter((r) => r.section.startsWith(prefix)).reduce((s, r) => s + r.amount, 0)

  return (
    <div className="space-y-6">
      <ReportHeader title="Tax summary" subtitle="Posted invoices less credit notes, and approved expenses, by tax. Defaults to this month." path={path} fileName="tax-summary" endsToday defaultFrom={`${(filters.get('to') || today()).slice(0, 7)}-01`} />
      <div className="filter-bar">
        <Field label="From"><Input type="date" value={filters.get('from')} onChange={(e) => filters.set('from', e.target.value)} /></Field>
        <Field label="To"><Input type="date" value={filters.get('to')} onChange={(e) => filters.set('to', e.target.value)} /></Field>
      </div>
      {rows.data && (
        <Card title="Net position">
          <Totals cells={[['Output GST', money(total('Output'))], ['Input GST', money(total('Input'))], ['Net GST payable', money(total('Output') - total('Input'))],
            ['TDS receivable', money(total('Deducted by'))], ['TDS payable', money(total('Deducted from'))]]} bare />
          <p className="mt-2 text-xs text-muted">Indicative: input GST is shown as booked, before any eligibility checks your accountant applies.</p>
        </Card>
      )}
      {rows.isLoading && <p className="text-sm text-muted">Loading…</p>}
      {rows.data?.length === 0 && <Card><p className="text-sm text-muted">No taxes in this period.</p></Card>}
      {sections.map(([section, items]) => (
        <Card key={section} title={section}>
          <div className="relative -mx-5 overflow-x-auto first:-mt-5 last:-mb-5">
            <table className="w-full text-sm">
              <thead className="table-head">
                <tr><th className="px-5 py-2 font-medium">Tax</th><th className="px-3 py-2 text-right font-medium">Rate</th><th className="px-3 py-2 text-right font-medium">On</th><th className="px-5 py-2 text-right font-medium">Amount</th></tr>
              </thead>
              <tbody className="divide-y divide-rule">
                {items!.map((r) => (
                  <tr key={r.code + r.rate}>
                    <td className="px-5 py-2"><span className="font-medium">{r.code}</span> <span className="text-muted">{r.name}</span></td>
                    <td className="px-3 py-2 text-right tabular-nums">{r.rate}%</td>
                    <td className="px-3 py-2 text-right tabular-nums">{money(r.baseAmount)}</td>
                    <td className="px-5 py-2 text-right font-medium tabular-nums">{money(r.amount)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </Card>
      ))}
    </div>
  )
}
