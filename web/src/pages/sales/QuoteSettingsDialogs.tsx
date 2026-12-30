import { useState } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import { api, json } from '../../lib/api'
import { useSave } from '../../lib/useSave'
import { Alert, Button, DialogFooter, Field, IconButton, Input, Modal, Select, Textarea, fieldErrors } from '../../components/ui'
import type { CustomField, QuoteSettings } from './salesTypes'

function useSaveSettings<T>(path: string, onClose: () => void) {
  const queryClient = useQueryClient()
  return useSave((body: T) => api<QuoteSettings>(`/quotes/settings/${path}`, json(body, 'PUT')), [['/quotes']], (saved) => {
    queryClient.setQueryData(['/quotes', 'settings'], saved)
    onClose()
  })
}

export function QuotePreferencesDialog({ settings, onClose }: { settings: QuoteSettings; onClose: () => void }) {
  const [form, setForm] = useState(settings.preferences)
  const save = useSaveSettings<typeof form>('preferences', onClose)
  const err = (name: string) => fieldErrors(save.problem?.errors, name)
  return (
    <Modal title="Quote preferences" open onClose={onClose}>
      <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); save.mutate(form) }}>
        <p className="text-sm text-ink-2">These fill in every new quote. You can change them on each one.</p>
        <Field label="Quotes are valid for (days)" error={err('validityDays')}>
          <Input required type="number" min="1" max="365" className="w-32" value={form.validityDays || ''} onChange={(e) => setForm({ ...form, validityDays: Number(e.target.value) })} />
        </Field>
        <Field label="Notes to the customer" error={err('remarks')}><Input value={form.remarks ?? ''} onChange={(e) => setForm({ ...form, remarks: e.target.value || null })} /></Field>
        <Field label="Terms and conditions" error={err('terms')}><Textarea rows={6} value={form.terms ?? ''} onChange={(e) => setForm({ ...form, terms: e.target.value || null })} /></Field>
        {save.problem && !save.problem.errors && <Alert>{save.problem.title}</Alert>}
        <DialogFooter>
          <Button type="button" variant="secondary" onClick={onClose}>Cancel</Button>
          <Button type="submit" disabled={save.isPending}>Save preferences</Button>
        </DialogFooter>
      </form>
    </Modal>
  )
}

const fieldTypes: Record<number, string> = { 1: 'Text', 2: 'Number', 3: 'Date', 4: 'Yes or no', 5: 'Pick from a list' }

/** Choices are typed one to a line, so the text is kept as typed until it is saved. */
type Draft = CustomField & { key: number; text: string }

export function CustomFieldsDialog({ settings, onClose }: { settings: QuoteSettings; onClose: () => void }) {
  const [next, setNext] = useState(settings.customFields.length)
  const [fields, setFields] = useState<Draft[]>(() => settings.customFields.map((f, key) => ({ ...f, key, text: f.choices.join('\n') })))
  const save = useSaveSettings<CustomField[]>('custom-fields', onClose)
  const err = (name: string) => fieldErrors(save.problem?.errors, name)
  const set = (i: number, patch: Partial<Draft>) => setFields(fields.map((f, j) => (j === i ? { ...f, ...patch } : f)))
  const move = (i: number, by: number) => {
    const list = [...fields]
    const [moved] = list.splice(i, 1)
    list.splice(i + by, 0, moved)
    setFields(list)
  }
  const add = () => {
    setFields([...fields, { id: null, label: '', type: 1, choices: [], required: false, showInList: false, showInPrint: true, isActive: true, key: next, text: '' }])
    setNext(next + 1)
  }
  return (
    <Modal title="Custom fields on quotes" open sheet onClose={onClose}>
      <form className="space-y-5" onSubmit={(e) => { e.preventDefault(); save.mutate(fields.map((f) => ({ ...f, key: undefined, text: undefined, choices: f.text.split('\n') }))) }}>
        <p className="text-sm text-ink-2">Add the details your quotes need, such as a delivery period or a salesperson. They show on the quote form in this order.</p>
        {err('fields') && <Alert>{err('fields')!.join(' ')}</Alert>}
        {save.problem && !save.problem.errors && <Alert>{save.problem.title}</Alert>}
        {fields.length === 0 && <p className="border-y border-rule py-6 text-center text-sm text-muted">No custom fields yet.</p>}
        <ol className="divide-y divide-rule border-y border-rule empty:hidden">
          {fields.map((f, i) => {
            const name = f.label || `field ${i + 1}`
            return (
              <li key={f.key} className="space-y-3 py-4">
                <div className="flex flex-wrap items-start gap-3">
                  <Field label="Name" error={err(`fields[${i}].label`)} className="min-w-48 flex-1"><Input required maxLength={60} value={f.label} onChange={(e) => set(i, { label: e.target.value })} /></Field>
                  <Field label="Type" error={err(`fields[${i}].type`)} className="w-44">
                    <Select value={f.type} disabled={!!f.id} onChange={(e) => set(i, { type: Number(e.target.value) as CustomField['type'] })}>
                      {Object.entries(fieldTypes).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
                    </Select>
                  </Field>
                  <div className="flex pt-6.5">
                    <IconButton icon="chevron" label={`Move ${name} up`} className="[&_svg]:-rotate-90" disabled={i === 0} onClick={() => move(i, -1)} />
                    <IconButton icon="chevron" label={`Move ${name} down`} className="[&_svg]:rotate-90" disabled={i === fields.length - 1} onClick={() => move(i, 1)} />
                    <IconButton icon="trash" label={`Remove ${name}`} onClick={() => setFields(fields.filter((_, j) => j !== i))} />
                  </div>
                </div>
                {f.type === 5 && <Field label="Choices, one to a line" error={err(`fields[${i}].choices`)}><Textarea rows={3} value={f.text} onChange={(e) => set(i, { text: e.target.value })} /></Field>}
                <div className="flex flex-wrap gap-x-5 gap-y-2 text-sm">
                  {([['required', 'Required'], ['showInList', 'Show in the list'], ['showInPrint', 'Print on the quote'], ['isActive', 'In use']] as const).map(([k, label]) => (
                    <label key={k} className="flex items-center gap-2"><input type="checkbox" checked={f[k]} onChange={(e) => set(i, { [k]: e.target.checked })} />{label}</label>
                  ))}
                </div>
              </li>
            )
          })}
        </ol>
        <Button type="button" variant="secondary" icon="plus" disabled={fields.length >= 30} onClick={add}>Add field</Button>
        <DialogFooter>
          <Button type="button" variant="secondary" onClick={onClose}>Cancel</Button>
          <Button type="submit" disabled={save.isPending}>Save fields</Button>
        </DialogFooter>
      </form>
    </Modal>
  )
}
