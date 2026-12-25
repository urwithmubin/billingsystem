import { useQuery } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { Link } from 'react-router-dom'
import { api, json, type Problem } from '../../lib/api'
import { useAccess } from '../../lib/access'
import { useSave } from '../../lib/useSave'
import { useUrlFilters } from '../../components/ListFilters'
import { ActionMenu, Alert, Badge, Button, Card, DialogFooter, Field, Input, Modal, Notice, PageHeader, PageState, Select, Tabs, fieldErrors } from '../../components/ui'

type EmailSettings = { host: string; port: number; username: string; fromAddress: string; fromName: string; rowVersion: number }
type WhatsAppSettings = {
  businessAccountId: string; displayPhoneNumber: string; verifiedName: string | null; defaultCountryCode: string
  templateStatus: string; templateText: string; checkedAt: string; rowVersion: number
}
type Settings = { email: EmailSettings | null; whatsApp: WhatsAppSettings | null; platformEmail: boolean }
type PhoneNumber = { id: string; displayPhoneNumber: string; verifiedName: string | null }
type ConnectResult = { settings: WhatsAppSettings | null; chooseNumber: PhoneNumber[] | null; needsPin: boolean }

const settingsKey = ['/messaging/settings']

/** The tenant's own e-mail and WhatsApp accounts, used for everything the system sends on its behalf. */
export function MessagingPage() {
  const { isAdmin, ready } = useAccess()
  const { get, set } = useUrlFilters()
  const settings = useQuery({ queryKey: settingsKey, queryFn: () => api<Settings>('/messaging/settings'), enabled: isAdmin })
  const tab = get('tab') === 'whatsapp' ? 'whatsapp' : 'email'
  if (ready && !isAdmin) return <PageState error="Only an administrator can change how messages are sent." />
  if (!settings.data) return <PageState error={settings.isError && 'These settings could not be loaded. Use Refresh at the top of the page.'} />

  return (
    <div className="max-w-4xl space-y-6">
      <PageHeader title="E-mail & WhatsApp" subtitle={<>Connect your own accounts, and the system sends from them. Every message is kept in the <Link className="link" to="/setup/emails">message log</Link>.</>} />
      <Tabs label="Channel" value={tab} onChange={(v) => set('tab', v === 'email' ? '' : v)} items={[['email', 'E-mail'], ['whatsapp', 'WhatsApp']]} />
      {tab === 'email'
        ? <EmailCard key={settings.data.email?.rowVersion ?? 'new'} saved={settings.data.email} platformEmail={settings.data.platformEmail} />
        : <WhatsAppCard key={settings.data.whatsApp?.rowVersion ?? 'new'} saved={settings.data.whatsApp} />}
    </div>
  )
}

const State = ({ on }: { on: boolean }) => <Badge tone={on ? 'good' : 'neutral'}>{on ? 'Connected' : 'Not connected'}</Badge>
const problemText = (p: Problem | null) => (p && !p.errors ? p.title ?? 'Something went wrong.' : null)

function EmailCard({ saved, platformEmail }: { saved: EmailSettings | null; platformEmail: boolean }) {
  const [form, setForm] = useState({
    fromName: saved?.fromName ?? '', fromAddress: saved?.fromAddress ?? '', host: saved?.host ?? '', port: String(saved?.port ?? 587),
    username: saved && saved.username !== saved.fromAddress ? saved.username : '', password: '',
  })
  const [dialog, setDialog] = useState<'test' | 'remove' | null>(null)
  const save = useSave(() => api<EmailSettings>('/messaging/email', json({ ...form, port: Number(form.port) || null, password: form.password || null, rowVersion: saved?.rowVersion }, 'PUT')), [settingsKey])
  const err = (name: string) => fieldErrors(save.problem?.errors, name)
  const bind = (name: keyof typeof form) => ({ value: form[name], onChange: (e: { target: { value: string } }) => setForm({ ...form, [name]: e.target.value }) })
  const general = problemText(save.problem)

  return (
    <Card title={<span className="flex items-center gap-2.5">E-mail account <State on={!!saved} /></span>}
      actions={saved && <div className="flex gap-2"><Button type="button" variant="secondary" onClick={() => setDialog('test')}>Send test</Button><ActionMenu items={[{ label: 'Remove account…', danger: true, onSelect: () => setDialog('remove') }]} /></div>}>
      <form className="space-y-5" onSubmit={(e) => { e.preventDefault(); save.mutate(undefined) }}>
        {!saved && (platformEmail
          ? <Notice>Until you connect an account, approval requests and reports are sent from the platform's address. Invoices to customers need your own.</Notice>
          : <Notice tone="warn">No e-mail is going out now. Connect an account to send approval requests, password resets, reports and invoices.</Notice>)}
        <div className="grid gap-4 sm:grid-cols-2">
          <Field label="Sender name" error={err('fromName')} hint="Shown to the people you write to"><Input required maxLength={100} autoComplete="organization" {...bind('fromName')} /></Field>
          <Field label="Sender e-mail" error={err('fromAddress')}><Input required type="email" autoComplete="email" {...bind('fromAddress')} /></Field>
          <Field label="Mail server (SMTP)" error={err('host')} hint="For Gmail, smtp.gmail.com"><Input required spellCheck={false} autoCapitalize="none" {...bind('host')} /></Field>
          <Field label="Port" error={err('port')} hint="587 for most providers, or 465"><Input required inputMode="numeric" {...bind('port')} /></Field>
          <Field label="Username (optional)" error={err('username')} hint="Only if it differs from the sender e-mail"><Input autoComplete="off" spellCheck={false} autoCapitalize="none" {...bind('username')} /></Field>
          <Field label="Password" error={err('password')} hint={saved ? 'Saved. Leave blank to keep it.' : 'Gmail needs an app password, not your usual one'}>
            <Input type="password" autoComplete="new-password" required={!saved} {...bind('password')} />
          </Field>
        </div>
        {general && <Alert>{general}</Alert>}
        <div className="flex flex-wrap items-center gap-3">
          <Button type="submit" disabled={save.isPending}>{save.isPending ? 'Checking the account…' : saved ? 'Save changes' : 'Connect e-mail'}</Button>
          <p className="text-xs text-muted">We sign in to your mail server before saving. The password is stored encrypted.</p>
        </div>
      </form>
      {dialog === 'test' && <TestDialog channel="email" onClose={() => setDialog(null)} />}
      {dialog === 'remove' && <RemoveDialog channel="email" onClose={() => setDialog(null)}>{platformEmail
        ? "Approval requests and reports will go out from the platform's address again. Invoices can no longer be e-mailed."
        : 'No e-mail will go out until you connect an account again, password resets included.'}</RemoveDialog>}
    </Card>
  )
}

const templateStates: Record<string, { tone: 'good' | 'warn' | 'bad'; text: string }> = {
  APPROVED: { tone: 'good', text: 'WhatsApp approved the invoice message. You can send posted invoices from the invoice page.' },
  PENDING: { tone: 'warn', text: 'WhatsApp is reviewing the invoice message. You can send invoices once it is approved.' },
  REJECTED: { tone: 'bad', text: 'WhatsApp rejected the invoice message. Open WhatsApp Manager to see why.' },
}

function WhatsAppCard({ saved }: { saved: WhatsAppSettings | null }) {
  const [form, setForm] = useState({ businessAccountId: saved?.businessAccountId ?? '', accessToken: '', defaultCountryCode: saved?.defaultCountryCode ?? '91', phoneNumberId: '', pin: '' })
  const [ask, setAsk] = useState<ConnectResult | null>(null)
  const [dialog, setDialog] = useState<'test' | 'remove' | null>(null)
  const save = useSave(() => api<ConnectResult>('/messaging/whatsapp', json({
    ...form, accessToken: form.accessToken || null, phoneNumberId: form.phoneNumberId || null, pin: form.pin || null, rowVersion: saved?.rowVersion,
  }, 'PUT')), [settingsKey], (r) => setAsk(r.settings ? null : r))
  const refresh = useSave(() => api<WhatsAppSettings>('/messaging/whatsapp/refresh', { method: 'POST' }), [settingsKey])
  const err = (name: string) => fieldErrors(save.problem?.errors, name)
  const bind = (name: keyof typeof form) => ({ value: form[name], onChange: (e: { target: { value: string } }) => setForm({ ...form, [name]: e.target.value }) })
  const general = problemText(save.problem) ?? problemText(refresh.problem)
  const approved = saved?.templateStatus === 'APPROVED'
  const state = saved && (templateStates[saved.templateStatus] ?? { tone: 'warn' as const, text: `WhatsApp has set the invoice message to "${saved.templateStatus.toLowerCase()}". Open WhatsApp Manager to see why.` })
  // Another account means other numbers, so earlier questions no longer apply.
  const changeAccount = (businessAccountId: string) => { setAsk(null); setForm({ ...form, businessAccountId, phoneNumberId: '', pin: '' }) }

  function submit(e: FormEvent) {
    e.preventDefault()
    save.mutate(undefined)
  }

  return (
    <Card title={<span className="flex items-center gap-2.5">WhatsApp Business account <State on={!!saved} /></span>}
      actions={saved && <div className="flex gap-2">{approved && <Button type="button" variant="secondary" onClick={() => setDialog('test')}>Send test</Button>}<ActionMenu items={[{ label: 'Disconnect…', danger: true, onSelect: () => setDialog('remove') }]} /></div>}>
      <form className="space-y-5" onSubmit={submit}>
        {saved && state && (
          <>
            <p className="text-sm text-ink-2">Messages are sent from <strong className="text-ink">{saved.displayPhoneNumber}</strong>{saved.verifiedName && ` (${saved.verifiedName})`}.</p>
            <Notice tone={state.tone} action={!approved && <Button type="button" variant="secondary" disabled={refresh.isPending} onClick={() => refresh.mutate(undefined)}>{refresh.isPending ? 'Checking…' : 'Check again'}</Button>}>{state.text}</Notice>
            <div>
              <h3 className="mb-1.5 text-sm font-medium text-ink-2">Invoice message</h3>
              <p className="rounded-control bg-sunken p-3 text-sm text-ink-2">{saved.templateText.replace(/\{\{(\w+)\}\}/g, (_, name: string) => `[${name.replace('_', ' ')}]`)}</p>
            </div>
          </>
        )}
        {!saved && <p className="max-w-[75ch] text-sm text-ink-2">Enter your account ID and access token. We find your number and submit the invoice message to WhatsApp for approval. Both are in <a className="link" href="https://business.facebook.com/settings" target="_blank" rel="noreferrer">Meta Business settings</a>: the ID under WhatsApp accounts, the token under System users.</p>}
        <div className="grid gap-4 sm:grid-cols-2">
          <Field label="WhatsApp Business account ID" error={err('businessAccountId')}><Input required inputMode="numeric" autoComplete="off" value={form.businessAccountId} onChange={(e) => changeAccount(e.target.value)} /></Field>
          <Field label="Access token" error={err('accessToken')} hint={saved ? 'Saved. Leave blank to keep it.' : 'A permanent token with both WhatsApp permissions'}>
            <Input type="password" autoComplete="new-password" required={!saved} {...bind('accessToken')} />
          </Field>
          <Field label="Default country code" error={err('defaultCountryCode')} hint="Added to customer numbers saved without one"><Input required inputMode="numeric" maxLength={4} {...bind('defaultCountryCode')} /></Field>
          {ask?.chooseNumber && (
            <Field label="Send from" error={err('phoneNumberId')} hint="This account has more than one number">
              <Select required value={form.phoneNumberId} onChange={(e) => setForm({ ...form, phoneNumberId: e.target.value })}>
                <option value="">Select a number</option>
                {ask.chooseNumber.map((n) => <option key={n.id} value={n.id}>{n.displayPhoneNumber}{n.verifiedName && ` (${n.verifiedName})`}</option>)}
              </Select>
            </Field>
          )}
          {ask?.needsPin && (
            <Field label="Six-digit PIN" error={err('pin')} hint="The number's two-step verification PIN. If it has none, choose one and keep it safe.">
              <Input required inputMode="numeric" maxLength={6} autoComplete="off" {...bind('pin')} />
            </Field>
          )}
        </div>
        {ask && !save.isPending && <Notice tone="warn">{ask.needsPin ? 'This number is not registered for sending yet. Enter its PIN to finish.' : 'Pick the number to send from to finish.'}</Notice>}
        {general && <Alert>{general}</Alert>}
        <div className="flex flex-wrap items-center gap-3">
          <Button type="submit" disabled={save.isPending}>{save.isPending ? 'Checking with WhatsApp…' : ask ? 'Finish connecting' : saved ? 'Save changes' : 'Connect WhatsApp'}</Button>
          <p className="text-xs text-muted">The token is stored encrypted. Meta bills you for the messages.</p>
        </div>
      </form>
      {dialog === 'test' && <TestDialog channel="whatsapp" onClose={() => setDialog(null)} />}
      {dialog === 'remove' && <RemoveDialog channel="whatsapp" onClose={() => setDialog(null)}>Invoices can no longer be sent by WhatsApp. Your account at Meta stays as it is.</RemoveDialog>}
    </Card>
  )
}

function TestDialog({ channel, onClose }: { channel: 'email' | 'whatsapp'; onClose: () => void }) {
  const [to, setTo] = useState('')
  const send = useSave(() => api<{ sent: boolean; error: string | null }>(`/messaging/${channel}/test`, json({ to })), [['/email-outbox']])
  const email = channel === 'email'
  return (
    <Modal title={email ? 'Send a test e-mail' : 'Send a test WhatsApp message'} open onClose={onClose}>
      <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); send.mutate(undefined) }}>
        <Field label={email ? 'Send to' : 'WhatsApp number'} error={fieldErrors(send.problem?.errors, 'to')} hint={email ? undefined : 'It receives the invoice message with sample details'}>
          <Input required type={email ? 'email' : 'tel'} value={to} onChange={(e) => setTo(e.target.value)} />
        </Field>
        {problemText(send.problem) && <Alert>{problemText(send.problem)}</Alert>}
        {send.data && !send.isPending && (send.data.sent
          ? <Notice tone="good">{email ? 'Your mail server accepted it. Check the inbox, and the spam folder.' : 'WhatsApp accepted it. It should arrive within a minute.'}</Notice>
          : <Alert>{send.data.error}</Alert>)}
        <DialogFooter><Button type="submit" disabled={send.isPending}>{send.isPending ? 'Sending…' : 'Send test'}</Button></DialogFooter>
      </form>
    </Modal>
  )
}

function RemoveDialog({ channel, children, onClose }: { channel: 'email' | 'whatsapp'; children: string; onClose: () => void }) {
  const remove = useSave(() => api<void>(`/messaging/${channel}`, { method: 'DELETE' }), [settingsKey], onClose)
  const label = channel === 'email' ? 'Remove account' : 'Disconnect'
  return (
    <Modal title={channel === 'email' ? 'Remove the e-mail account?' : 'Disconnect WhatsApp?'} open onClose={onClose}>
      <div className="space-y-4">
        <p className="text-sm text-ink-2">{children}</p>
        {remove.problem && <Alert>{remove.problem.title}</Alert>}
        <DialogFooter>
          <Button type="button" variant="secondary" onClick={onClose}>Keep it</Button>
          <Button type="button" variant="danger" disabled={remove.isPending} onClick={() => remove.mutate(undefined)}>{label}</Button>
        </DialogFooter>
      </div>
    </Modal>
  )
}
