import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { Link } from 'react-router-dom'
import { api, json } from '../../lib/api'
import { useAccess } from '../../lib/access'
import { useSave } from '../../lib/useSave'
import { Alert, Button, DialogFooter, Field, Input, Modal, Notice, Textarea, fieldErrors } from '../../components/ui'
import type { Quote } from './salesTypes'

type Options = { email: boolean; customerEmail: string | null }

/** E-mails the quote to the customer from the tenant's own account. A draft becomes sent. */
export function SendQuoteDialog({ quote, onClose }: { quote: Quote; onClose: () => void }) {
  const options = useQuery({ queryKey: ['/quotes', quote.id, 'send'], queryFn: () => api<Options>(`/quotes/${quote.id}/send`), staleTime: 0 })
  return (
    <Modal title={`Send ${quote.quoteNo}`} open onClose={onClose}>
      {options.data
        ? <Form quote={quote} options={options.data} onClose={onClose} />
        : options.isError ? <Alert>The sending options could not be loaded. Close this and try again.</Alert> : <span role="status" aria-label="Loading" className="skeleton h-24 w-full" />}
    </Modal>
  )
}

function Form({ quote, options, onClose }: { quote: Quote; options: Options; onClose: () => void }) {
  const { can, isAdmin } = useAccess()
  const [to, setTo] = useState(options.customerEmail ?? '')
  const [note, setNote] = useState('')
  // The quote is refreshed when the dialog closes: a new version would replace the page, and this message with it.
  const send = useSave(() => api<void>(`/quotes/${quote.id}/send`, json({ to, note: note || null })), [['/email-outbox']])
  const mark = useSave(() => api(`/quotes/${quote.id}/sent`, json({ rowVersion: quote.rowVersion })), [], onClose)

  if (send.isSuccess) {
    return (
      <div className="space-y-4">
        <Notice tone="good">On its way to {to}.{can('audit.view') && <> The <Link className="link" to="/setup/emails">message log</Link> shows when it has been sent.</>}</Notice>
        <DialogFooter><Button type="button" onClick={onClose}>Done</Button></DialogFooter>
      </div>
    )
  }
  if (!options.email) {
    return (
      <div className="space-y-4">
        <Notice tone="warn">Your e-mail account is not connected. {isAdmin ? <Link className="link" to="/setup/messaging">Connect it in settings</Link> : 'Ask an administrator to connect it in settings.'}</Notice>
        <p className="text-sm text-ink-2">You can also print the quote or save it as a PDF, send it yourself{quote.status === 1 ? ', and mark it as sent here.' : '.'}</p>
        {mark.problem && <Alert>{mark.problem.title}</Alert>}
        <DialogFooter>
          <Button type="button" variant="secondary" onClick={onClose}>Close</Button>
          {quote.status === 1 && <Button type="button" disabled={mark.isPending} onClick={() => mark.mutate(undefined)}>Mark as sent</Button>}
        </DialogFooter>
      </div>
    )
  }
  return (
    <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); send.mutate(undefined) }}>
      <Field label="Customer e-mail" error={fieldErrors(send.problem?.errors, 'to')}><Input required type="email" value={to} onChange={(e) => setTo(e.target.value)} /></Field>
      <Field label="Note (optional)" error={fieldErrors(send.problem?.errors, 'note')}><Textarea maxLength={1000} value={note} onChange={(e) => setNote(e.target.value)} /></Field>
      <p className="text-sm text-muted">The e-mail lists the lines, the tax, the total, the validity and your terms. It has no PDF attached.</p>
      {send.problem && !send.problem.errors && <Alert>{send.problem.title}</Alert>}
      <DialogFooter><Button type="submit" disabled={send.isPending}>{send.isPending ? 'Sending…' : 'Send by e-mail'}</Button></DialogFooter>
    </form>
  )
}
