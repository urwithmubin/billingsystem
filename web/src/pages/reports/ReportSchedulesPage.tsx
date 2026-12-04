import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { api, json } from '../../lib/api'
import { date } from '../../lib/format'
import { useSave } from '../../lib/useSave'
import { DataTable } from '../../components/DataTable'
import { Alert, Button, Card, Field, Input, Modal, Select, fieldErrors } from '../../components/ui'

type Schedule = {
  id: string; name: string; report: string; reportTitle: string; format: string; frequency: number; recipients: string[]; nextRunOn: string
  nextPeriod: string; ownerName: string; isActive: boolean; lastRunAt: string | null; lastError: string | null; sentCount: number; rowVersion: number
}
type ReportOption = { key: string; title: string }
const frequencies: [number, string, string][] = [
  [1, 'Daily', 'every morning, for the day before'],
  [2, 'Weekly', 'every Monday, for the week before'],
  [3, 'Monthly', 'on the 1st, for the month before'],
]

export function ReportSchedulesPage() {
  const list = useQuery({ queryKey: ['report-schedules'], queryFn: () => api<Schedule[]>('/report-schedules') })
  const [editing, setEditing] = useState<Schedule | 'new' | null>(null)
  const [sent, setSent] = useState<string | null>(null)
  const send = useSave((s: Schedule) => api(`/report-schedules/${s.id}/send`, { method: 'POST' }), [['report-schedules']], () => setSent('Sent. It is on its way to the recipients.'))

  return (
    <div className="space-y-6">
      <div className="flex flex-wrap items-end justify-between gap-3">
        <div>
          <h1 className="text-2xl font-semibold text-slate-900">Scheduled reports</h1>
          <p className="mt-1 max-w-3xl text-sm text-slate-600">
            E-mail a report as an Excel or CSV attachment every day, week or month. It runs with your access, so recipients see only what you can see.
          </p>
        </div>
        <Button onClick={() => setEditing('new')}>New schedule</Button>
      </div>
      {send.problem && <Alert>{send.problem.title}</Alert>}
      {sent && <p className="text-sm text-green-700">{sent}</p>}
      <Card>
        <DataTable
          rows={list.data}
          loading={list.isLoading}
          empty="No scheduled reports yet."
          columns={[
            { header: 'Name', cell: (s) => <span><span className="font-medium">{s.name}</span><span className="block text-xs text-slate-500">{s.reportTitle} · {s.format === 'csv' ? 'CSV' : 'Excel'}</span></span> },
            { header: 'How often', cell: (s) => frequencies.find(([v]) => v === s.frequency)?.[1], className: 'hidden md:table-cell' },
            { header: 'Next', cell: (s) => s.isActive ? <span>{date(s.nextRunOn)}<span className="block text-xs text-slate-500">covers {s.nextPeriod}</span></span> : '–', className: 'whitespace-nowrap' },
            { header: 'Recipients', cell: (s) => <span className="text-sm">{s.recipients.join(', ')}</span>, className: 'hidden lg:table-cell' },
            { header: 'Sent', cell: (s) => s.sentCount, className: 'hidden md:table-cell' },
            {
              header: 'Status', cell: (s) => s.isActive
                ? <span className="text-xs font-medium text-green-700">Active</span>
                : <span className="text-xs font-medium text-amber-700">Paused{s.lastError ? `: ${s.lastError}` : ''}</span>,
            },
            {
              header: '', cell: (s) => (
                <div className="flex justify-end gap-1 whitespace-nowrap">
                  <Button variant="ghost" disabled={send.isPending} onClick={() => { setSent(null); send.mutate(s) }}>Send now</Button>
                  <Button variant="ghost" onClick={() => setEditing(s)}>Edit</Button>
                </div>
              ),
            },
          ]}
        />
      </Card>
      {editing && <EditSchedule schedule={editing === 'new' ? null : editing} onClose={() => setEditing(null)} />}
    </div>
  )
}

function EditSchedule({ schedule, onClose }: { schedule: Schedule | null; onClose: () => void }) {
  const reports = useQuery({ queryKey: ['report-options'], queryFn: () => api<ReportOption[]>('/report-schedules/reports') }).data ?? []
  const [form, setForm] = useState({
    name: schedule?.name ?? '', report: schedule?.report ?? 'invoice-register', format: schedule?.format ?? 'xlsx', frequency: schedule?.frequency ?? 3,
    recipients: schedule?.recipients.join(', ') ?? '', isActive: schedule?.isActive ?? true,
  })
  const body = () => ({ ...form, recipients: form.recipients.split(/[\s,;]+/).filter(Boolean), rowVersion: schedule?.rowVersion })
  const save = useSave(() => schedule ? api(`/report-schedules/${schedule.id}`, json(body(), 'PUT')) : api('/report-schedules', json(body())), [['report-schedules']], onClose)
  const remove = useSave(() => api(`/report-schedules/${schedule!.id}`, { method: 'DELETE' }), [['report-schedules']], onClose)
  const err = (f: string) => fieldErrors(save.problem?.errors, f)
  return (
    <Modal title={schedule ? `Edit ${schedule.name}` : 'New scheduled report'} open onClose={onClose}>
      <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); save.mutate(undefined) }}>
        {save.problem && !save.problem.errors && <Alert>{save.problem.title}</Alert>}
        {schedule?.lastError && <Alert>Last run failed: {schedule.lastError}</Alert>}
        <div className="grid gap-4 sm:grid-cols-2">
          <Field label="Name" error={err('name')}><Input value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} placeholder="e.g. Monthly invoice register" required /></Field>
          <Field label="Report" error={err('report')}>
            <Select value={form.report} onChange={(e) => setForm({ ...form, report: e.target.value })}>
              {reports.map((r) => <option key={r.key} value={r.key}>{r.title}</option>)}
            </Select>
          </Field>
          <Field label="How often" error={err('frequency')} hint={frequencies.find(([v]) => v === form.frequency)?.[2]}>
            <Select value={form.frequency} onChange={(e) => setForm({ ...form, frequency: Number(e.target.value) })}>
              {frequencies.map(([v, l]) => <option key={v} value={v}>{l}</option>)}
            </Select>
          </Field>
          <Field label="File" error={err('format')}>
            <Select value={form.format} onChange={(e) => setForm({ ...form, format: e.target.value })}>
              <option value="xlsx">Excel (.xlsx)</option>
              <option value="csv">CSV</option>
            </Select>
          </Field>
        </div>
        <Field label="Send to" error={err('recipients')} hint="E-mail addresses, separated by commas. Up to 20.">
          <Input value={form.recipients} onChange={(e) => setForm({ ...form, recipients: e.target.value })} placeholder="finance@example.com, ceo@example.com" required />
        </Field>
        {schedule && <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={form.isActive} onChange={(e) => setForm({ ...form, isActive: e.target.checked })} /> Active</label>}
        <div className="flex justify-between">
          {schedule ? <Button type="button" variant="ghost" onClick={() => remove.mutate(undefined)}>Delete</Button> : <span />}
          <Button type="submit" disabled={save.isPending}>Save</Button>
        </div>
      </form>
    </Modal>
  )
}
