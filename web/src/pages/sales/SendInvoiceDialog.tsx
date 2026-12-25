import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { Link } from 'react-router-dom'
import { api, json } from '../../lib/api'
import { useAccess } from '../../lib/access'
import { useSave } from '../../lib/useSave'
import { Alert, Button, DialogFooter, Field, Input, Modal, Notice, Tabs, Textarea, fieldErrors } from '../../components/ui'

type Options = { email: boolean; whatsApp: boolean; whatsAppInReview: boolean; customerEmail: string | null; customerPhone: string | null }

/** Sends the invoice details to the customer from the tenant's own e-mail or WhatsApp account. */
export function SendInvoiceDialog({ invoiceId, invoiceNo, onClose }: { invoiceId: string; invoiceNo: string; onClose: () => void }) {
  const options = useQuery({ queryKey: ['/invoices', invoiceId, 'send'], queryFn: () => api<Options>(`/invoices/${invoiceId}/send`), staleTime: 0 })
  return (
    <Modal title={`Send ${invoiceNo}`} open onClose={onClose}>
      {options.data
        ? <Form invoiceId={invoiceId} options={options.data} onClose={onClose} />
        : options.isError ? <Alert>The sending options could not be loaded. Close this and try again.</Alert> : <span role="status" aria-label="Loading" className="skeleton h-24 w-full" />}
    </Modal>
  )
}

function Form({ invoiceId, options, onClose }: { invoiceId: string; options: Options; onClose: () => void }) {
  const { can, isAdmin } = useAccess()
  const [channel, setChannel] = useState<'1' | '2'>(!options.email && options.whatsApp ? '2' : '1')
  const [to, setTo] = useState({ 1: options.customerEmail ?? '', 2: options.customerPhone ?? '' })
  const [note, setNote] = useState('')
  const email = channel === '1'
  const ready = email ? options.email : options.whatsApp
  const send = useSave(() => api<void>(`/invoices/${invoiceId}/send`, json({ channel: Number(channel), to: to[channel], note: email ? note || null : null })), [['/email-outbox']])

  if (send.isSuccess) {
    return (
      <div className="space-y-4">
        <Notice tone="good">On its way to {to[channel]}.{can('audit.view') && <> The <Link className="link" to="/setup/emails">message log</Link> shows when it has been sent.</>}</Notice>
        <DialogFooter><Button type="button" onClick={onClose}>Done</Button></DialogFooter>
      </div>
    )
  }
  return (
    <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); send.mutate(undefined) }}>
      <Tabs label="Send by" value={channel} onChange={(v) => { send.setProblem(null); setChannel(v) }} items={[['1', 'E-mail'], ['2', 'WhatsApp']]} />
      {!ready ? (
        <Notice tone="warn">
          {email ? 'Your e-mail account is not connected.' : 'WhatsApp is not connected.'}{' '}
          {isAdmin ? <Link className="link" to={`/setup/messaging${email ? '' : '?tab=whatsapp'}`}>Connect it in settings</Link> : 'Ask an administrator to connect it in settings.'}
        </Notice>
      ) : (
        <>
          {!email && options.whatsAppInReview && <Notice tone="warn">WhatsApp was still reviewing the invoice message when last checked. We check again when you send.</Notice>}
          <Field label={email ? 'Customer e-mail' : 'Customer WhatsApp number'} error={fieldErrors(send.problem?.errors, 'to')} hint={email ? undefined : 'Your default country code is added when it has none'}>
            <Input required type={email ? 'email' : 'tel'} value={to[channel]} onChange={(e) => setTo({ ...to, [channel]: e.target.value })} />
          </Field>
          {email && <Field label="Note (optional)" error={fieldErrors(send.problem?.errors, 'note')}><Textarea maxLength={1000} value={note} onChange={(e) => setNote(e.target.value)} /></Field>}
          <p className="text-sm text-muted">{email ? 'The e-mail lists the lines, the total, the amount due and the due date. It has no PDF attached.' : 'The message gives the invoice number, the amount due and the due date.'}</p>
          {send.problem && !send.problem.errors && <Alert>{send.problem.title}</Alert>}
          <DialogFooter><Button type="submit" disabled={send.isPending}>{send.isPending ? 'Sending…' : `Send by ${email ? 'e-mail' : 'WhatsApp'}`}</Button></DialogFooter>
        </>
      )}
    </form>
  )
}
