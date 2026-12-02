import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { api, json } from '../../lib/api'
import { useSave } from '../../lib/useSave'
import { Alert, Button, Card, Input, fieldErrors } from '../../components/ui'

type Rule = { id: string; documentType: string; name: string; pattern: string; minDigits: number; example: string; rowVersion: number }

export function NumberingPage() {
  const rules = useQuery({ queryKey: ['numbering-rules'], queryFn: () => api<Rule[]>('/numbering-rules') })
  return (
    <div className="space-y-6">
      <div>
        <h1 className="text-2xl font-semibold text-slate-900">Document numbering</h1>
        <p className="mt-1 text-sm text-slate-500">
          Tokens: {'{FY} {COMPANY} {BRANCH} {PROJECT} {CUSTOMER} {YYYY} {YY} {MM} {SEQ}'}. The sequence restarts whenever the text around {'{SEQ}'} changes.
        </p>
      </div>
      <Card>
        <div className="-m-5 divide-y divide-slate-100">
          {rules.data?.map((r) => <RuleRow key={r.id} rule={r} />)}
        </div>
      </Card>
    </div>
  )
}

function RuleRow({ rule }: { rule: Rule }) {
  const [pattern, setPattern] = useState(rule.pattern)
  const [minDigits, setMinDigits] = useState(rule.minDigits)
  const save = useSave(() => api(`/numbering-rules/${rule.id}`, json({ pattern, minDigits, rowVersion: rule.rowVersion }, 'PUT')), [['numbering-rules']])
  const dirty = pattern !== rule.pattern || minDigits !== rule.minDigits
  const errors = [...(fieldErrors(save.problem?.errors, 'pattern') ?? []), ...(fieldErrors(save.problem?.errors, 'minDigits') ?? [])]

  return (
    <div className="grid items-center gap-3 px-5 py-3 md:grid-cols-[180px_1fr_90px_220px_auto]">
      <div><p className="text-sm font-medium">{rule.name}</p><p className="text-xs text-slate-500">{rule.documentType}</p></div>
      <Input value={pattern} onChange={(e) => setPattern(e.target.value)} aria-label={`${rule.name} pattern`} />
      <Input type="number" min={1} max={12} value={minDigits} onChange={(e) => setMinDigits(Number(e.target.value))} aria-label="Minimum digits" />
      <code className="truncate text-xs text-slate-600">{rule.example}</code>
      <Button variant="secondary" disabled={!dirty || save.isPending} onClick={() => save.mutate(undefined)}>Save</Button>
      {errors.length > 0 && <div className="md:col-span-5"><Alert>{errors.join(' ')}</Alert></div>}
    </div>
  )
}
