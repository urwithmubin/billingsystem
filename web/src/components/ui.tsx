import { useCallback, useEffect, useLayoutEffect, useRef, useState, type ButtonHTMLAttributes, type InputHTMLAttributes, type ReactNode, type SelectHTMLAttributes, type TextareaHTMLAttributes } from 'react'
import { createPortal } from 'react-dom'
import { Link, NavLink } from 'react-router-dom'
import { Icon, type IconName } from './Icon'

export const cx = (...parts: (string | false | null | undefined)[]) => parts.filter(Boolean).join(' ')

type ButtonProps = ButtonHTMLAttributes<HTMLButtonElement> & { variant?: 'primary' | 'secondary' | 'ghost' | 'danger'; icon?: IconName }

const buttonBase = 'inline-flex min-h-10 items-center justify-center gap-2 rounded-control px-3.5 py-1.5 text-sm font-medium whitespace-nowrap transition-colors sm:min-h-9 disabled:cursor-not-allowed disabled:opacity-55'
const buttonLook = {
  primary: 'bg-accent-600 text-white shadow-card enabled:hover:bg-accent-700 enabled:active:bg-accent-800',
  secondary: 'border border-rule-strong bg-surface text-ink enabled:hover:border-faint enabled:hover:bg-sunken enabled:active:bg-well',
  ghost: 'text-ink-2 enabled:hover:bg-well enabled:hover:text-ink enabled:active:bg-rule',
  danger: 'bg-bad text-white shadow-card enabled:hover:bg-bad-strong',
}

/** One primary per page (and one per dialog). `danger` is only for the button that confirms a cancel or delete. */
export function Button({ variant = 'primary', icon, className, children, ...props }: ButtonProps) {
  return (
    <button className={cx(buttonBase, buttonLook[variant], className)} {...props}>
      {icon && <Icon name={icon} className="size-4 shrink-0" />}
      {children}
    </button>
  )
}

/** A square icon button. The label is read out and shown as a tooltip. */
export function IconButton({ icon, label, className, ...props }: ButtonHTMLAttributes<HTMLButtonElement> & { icon: IconName; label: string }) {
  return (
    <button type="button" aria-label={label} title={label}
      className={cx('inline-grid size-10 shrink-0 place-items-center rounded-control text-muted transition-colors sm:size-9 enabled:hover:bg-well enabled:hover:text-ink disabled:cursor-not-allowed disabled:opacity-55', className)} {...props}>
      <Icon name={icon} className="size-4" />
    </button>
  )
}

type FieldProps = { label: string; error?: string[]; hint?: string; children: ReactNode; className?: string }

export function Field({ label, error, hint, children, className }: FieldProps) {
  return (
    <label className={cx('flex min-w-0 flex-col gap-1.5 text-sm', !!error?.length && '[&_.control]:border-bad', className)}>
      <span className="font-medium text-ink-2">{label}</span>
      {children}
      {error?.length
        ? <span role="alert" className="flex items-start gap-1 text-xs text-bad"><Icon name="warning" className="mt-px size-3.5 shrink-0" />{error.join(' ')}</span>
        : hint && <span className="hint text-xs text-muted">{hint}</span>}
    </label>
  )
}

/** Full width unless the caller sets a width class (w-*), so callers can size controls without conflicting utilities. */
const sized = (className?: string) => cx('control', /(^|\s)(\w+:)?w-/.test(className ?? '') ? '' : 'w-full', className)

export function Input(props: InputHTMLAttributes<HTMLInputElement>) {
  return <input {...props} className={sized(props.className)} />
}

export function Select(props: SelectHTMLAttributes<HTMLSelectElement>) {
  return <select {...props} className={sized(props.className)} />
}

export function Textarea(props: TextareaHTMLAttributes<HTMLTextAreaElement>) {
  return <textarea {...props} className={cx(sized(props.className), 'min-h-20')} />
}

export function SearchInput({ className, ...props }: InputHTMLAttributes<HTMLInputElement>) {
  return (
    <span className={cx('relative block min-w-0', className ?? 'w-full sm:w-64')}>
      <Icon name="search" className="pointer-events-none absolute top-1/2 left-3 size-4 -translate-y-1/2 text-muted" />
      <input type="search" aria-label={props.placeholder} {...props} className="control w-full pl-9" />
    </span>
  )
}

/** Title, status and actions at the top of every page. `sticky` keeps a document's actions in reach while its lines scroll. */
export function PageHeader({ title, status, subtitle, back, actions, sticky }: {
  title: ReactNode; status?: ReactNode; subtitle?: ReactNode; back?: { to: string; label: string }; actions?: ReactNode; sticky?: boolean
}) {
  return (
    <header className={cx('flex flex-wrap items-end justify-between gap-x-6 gap-y-3 print:static', sticky && '-mx-4 bg-canvas px-4 py-3 sm:-mx-6 sm:px-6 lg:sticky lg:top-14 lg:z-[5] lg:border-b lg:border-rule -mt-3')}>
      <div className="min-w-0">
        {back && <Link to={back.to} className="mb-1 inline-flex items-center gap-1.5 text-sm text-muted transition-colors hover:text-accent-700 print:hidden"><Icon name="back" className="size-4" />{back.label}</Link>}
        <h1 className="flex flex-wrap items-center gap-x-3 gap-y-1 text-2xl font-semibold tracking-tight text-ink">{title}{status}</h1>
        {subtitle && <p className="mt-1 max-w-[75ch] text-sm text-muted">{subtitle}</p>}
      </div>
      {actions && <div className="flex flex-wrap items-center gap-2 print:hidden">{actions}</div>}
    </header>
  )
}

export function Card({ title, actions, children }: { title?: ReactNode; actions?: ReactNode; children: ReactNode }) {
  return (
    <section className="min-w-0 rounded-card border border-rule bg-surface shadow-card">
      {(title || actions) && (
        <header className="flex min-h-13 flex-wrap items-center justify-between gap-x-4 gap-y-2 border-b border-rule px-5 py-2">
          <h2 className="text-[15px] font-semibold text-ink">{title}</h2>
          {actions}
        </header>
      )}
      <div className="p-5">{children}</div>
    </section>
  )
}

/** The frame of every list page: optional status tabs, then search and filters on one line with the count, then the table. */
export function ListCard({ tabs, search, filters, count, children }: { tabs?: ReactNode; search?: ReactNode; filters?: ReactNode; count?: ReactNode; children: ReactNode }) {
  return (
    <section className="min-w-0 rounded-card border border-rule bg-surface shadow-card">
      {tabs && <div className="px-3">{tabs}</div>}
      <div className="flex flex-wrap items-center gap-2 border-b border-rule px-4 py-3 print:hidden">
        {search}
        {filters}
        <p className="ml-auto text-sm text-muted tabular-nums" aria-live="polite">{count}</p>
      </div>
      <div className="p-5">{children}</div>
    </section>
  )
}

const tabClass = (active: boolean) => cx('-mb-px shrink-0 border-b-2 px-3 py-2.5 text-sm font-medium whitespace-nowrap transition-colors',
  active ? 'border-accent-600 text-accent-700' : 'border-transparent text-muted hover:border-rule-strong hover:text-ink')

/** Switches the view of one page. The strip scrolls sideways on a phone instead of wrapping. */
export function Tabs<K extends string>({ items, value, onChange, label }: { items: readonly (readonly [K, string])[]; value: K; onChange: (key: K) => void; label: string }) {
  return (
    <div role="group" aria-label={label} className="flex overflow-x-auto border-b border-rule [scrollbar-width:none] print:hidden">
      {items.map(([key, text]) => <button key={key} type="button" aria-pressed={key === value} onClick={() => onChange(key)} className={cx(tabClass(key === value), 'outline-offset-[-2px]')}>{text}</button>)}
    </div>
  )
}

/** The same strip for sibling routes. */
export function LinkTabs({ items, label }: { items: { to: string; label: string }[]; label: string }) {
  return (
    <nav aria-label={label} className="flex overflow-x-auto border-b border-rule [scrollbar-width:none]">
      {items.map((t) => <NavLink key={t.to} to={t.to} end className={({ isActive }) => cx(tabClass(isActive), 'outline-offset-[-2px]')}>{t.label}</NavLink>)}
    </nav>
  )
}

/** Status filter for a list: "All" plus every state the document can be in. */
export function StatusTabs({ labels, value, onChange }: { labels: Record<number, { label: string }>; value: string; onChange: (value: string) => void }) {
  return <Tabs label="Status" value={value} onChange={onChange} items={[['', 'All'], ...Object.entries(labels).map(([k, v]) => [k, v.label] as const)]} />
}

const tones = {
  neutral: 'bg-well text-ink-2',
  info: 'bg-accent-50 text-accent-700',
  good: 'bg-good-tint text-good',
  warn: 'bg-warn-tint text-warn',
  bad: 'bg-bad-tint text-bad',
}
export type Tone = keyof typeof tones

export function Badge({ tone = 'neutral', children }: { tone?: Tone; children: ReactNode }) {
  return <span className={cx('inline-flex items-center rounded px-2 py-0.5 text-xs font-medium tracking-normal whitespace-nowrap', tones[tone])}>{children}</span>
}

export function StatusBadge({ active }: { active: boolean }) {
  return <Badge tone={active ? 'good' : 'neutral'}>{active ? 'Active' : 'Inactive'}</Badge>
}

const noticeTones = {
  info: 'border-accent-100 bg-accent-50 text-accent-800',
  good: 'border-good-rule bg-good-tint text-good',
  warn: 'border-warn-rule bg-warn-tint text-warn',
  bad: 'border-bad-rule bg-bad-tint text-bad',
}

export function Notice({ tone = 'info', children, action }: { tone?: keyof typeof noticeTones; children: ReactNode; action?: ReactNode }) {
  return (
    <div role={tone === 'bad' ? 'alert' : 'status'} className={cx('flex items-start gap-2.5 rounded-control border px-3.5 py-2.5 text-sm', noticeTones[tone])}>
      <Icon name={tone === 'good' ? 'check' : tone === 'info' ? 'info' : 'warning'} className="mt-0.5 size-4 shrink-0" />
      <div className="min-w-0 flex-1">{children}</div>
      {action}
    </div>
  )
}

export function Alert({ children }: { children: ReactNode }) {
  return <Notice tone="bad">{children}</Notice>
}

/** What a page shows before its record arrives, or when it cannot. */
export function PageState({ error }: { error?: string | false }) {
  if (error) return <Alert>{error}</Alert>
  return (
    <div role="status" aria-label="Loading" className="space-y-6">
      <span className="skeleton h-8 w-56" />
      <div className="space-y-4 rounded-card border border-rule bg-surface p-5">
        {['w-1/3', 'w-full', 'w-full', 'w-2/3'].map((w, i) => <span key={i} className={cx('skeleton h-5', w)} />)}
      </div>
    </div>
  )
}

/** One figure in a .stat-strip. */
export function Stat({ label, value, note, to, tone }: { label: string; value: ReactNode; note?: ReactNode; to?: string; tone?: 'bad' | 'warn' }) {
  const body = (
    <>
      <span className="block text-sm text-muted">{label}</span>
      <span className={cx('mt-1 block text-xl font-semibold tracking-tight whitespace-nowrap tabular-nums', tone === 'bad' ? 'text-bad' : tone === 'warn' ? 'text-warn' : 'text-ink')}>{value ?? <span className="skeleton h-7 w-28" />}</span>
      {note && <span className="mt-0.5 block text-xs text-muted">{note}</span>}
    </>
  )
  return to ? <Link to={to} className="stat transition-colors">{body}</Link> : <div>{body}</div>
}

export type Segment = { label: string; value: number; fill: string }

/** The settlement strip: one bar that shows how an amount is split. The labels beside it carry the exact figures. */
export function SettlementStrip({ segments, label }: { segments: Segment[]; label: string }) {
  const total = segments.reduce((s, x) => s + Math.max(0, x.value), 0)
  return (
    <div role="img" aria-label={`${label}: ${segments.map((s) => `${s.label} ${total ? Math.round((Math.max(0, s.value) / total) * 100) : 0}%`).join(', ')}`}
      className="flex h-3 w-full gap-0.5 overflow-hidden rounded bg-well">
      {total > 0 && segments.filter((s) => s.value > 0).map((s) => <span key={s.label} title={s.label} className={cx('min-w-1', s.fill)} style={{ flexGrow: s.value, flexBasis: 0 }} />)}
    </div>
  )
}

/** Totals of a document: a definition list with right-aligned figures. */
export function TotalRow({ label, value, strong }: { label: string; value: ReactNode; strong?: boolean }) {
  return (
    <div className={cx('flex justify-between gap-4', strong ? 'border-t border-rule pt-2 font-semibold text-ink' : 'text-ink-2')}>
      <dt>{label}</dt>
      <dd className="whitespace-nowrap tabular-nums">{value}</dd>
    </div>
  )
}

export type MenuItem = { label: string; icon?: IconName; onSelect?: () => void; danger?: boolean; disabled?: boolean; checked?: boolean; items?: MenuItem[] }

function MenuButton({ item, close, nested }: { item: MenuItem; close: () => void; nested?: boolean }) {
  const [open, setOpen] = useState(false)
  const look = cx('flex w-full items-center gap-2.5 rounded-control px-3 py-2 text-left text-sm whitespace-nowrap transition-colors disabled:opacity-55', nested && 'pl-9.5',
    item.danger ? 'text-bad hover:bg-bad-tint' : 'text-ink-2 hover:bg-well hover:text-ink')
  if (item.items) {
    return (
      <div role="group" aria-label={item.label}>
        <button type="button" aria-expanded={open} disabled={item.disabled} onClick={() => setOpen(!open)} className={look}>
          {item.icon && <Icon name={item.icon} className="size-4 shrink-0 text-muted" />}
          <span className="flex-1">{item.label}</span>
          <Icon name="chevron" className={cx('size-4 shrink-0 text-muted transition-transform', open && 'rotate-90')} />
        </button>
        {open && item.items.map((i) => <MenuButton key={i.label} item={i} close={close} nested />)}
      </div>
    )
  }
  return (
    <button type="button" aria-pressed={item.checked} disabled={item.disabled} onClick={() => { close(); item.onSelect?.() }} className={look}>
      {item.icon && <Icon name={item.icon} className="size-4 shrink-0 text-muted" />}
      <span className="flex-1">{item.label}</span>
      {item.checked && <Icon name="tick" className="size-4 shrink-0 text-accent-600" />}
    </button>
  )
}

/** Less-used actions of a page, behind one button. An item with its own `items` opens them below itself. */
export function ActionMenu({ items, label = 'More actions' }: { label?: string; items: (false | null | undefined | MenuItem)[] }) {
  const [open, setOpen] = useState(false)
  const ref = useRef<HTMLDivElement>(null)
  const panel = useRef<HTMLDivElement>(null)
  const close = () => { setOpen(false); ref.current?.querySelector('button')?.focus() }
  useEffect(() => {
    if (!open) return
    const click = (e: MouseEvent) => { if (!ref.current?.contains(e.target as Node)) setOpen(false) }
    const key = (e: KeyboardEvent) => {
      if (e.key !== 'Escape') return
      setOpen(false)
      ref.current?.querySelector('button')?.focus()
    }
    document.addEventListener('mousedown', click)
    document.addEventListener('keydown', key)
    return () => { document.removeEventListener('mousedown', click); document.removeEventListener('keydown', key) }
  }, [open])
  // Opens towards the middle of the screen: on a phone the button can be at either edge.
  useLayoutEffect(() => {
    const menu = panel.current
    if (!open || !menu || !ref.current) return
    const fits = ref.current.getBoundingClientRect().right - menu.offsetWidth >= 8
    menu.style.right = fits ? '0' : 'auto'
    menu.style.left = fits ? 'auto' : '0'
  }, [open])
  const shown = items.filter((i) => !!i)
  if (shown.length === 0) return null
  return (
    <div ref={ref} className="relative">
      <Button type="button" variant="secondary" aria-expanded={open} title={label} onClick={() => setOpen(!open)} className="px-2.5"><Icon name="dots" className="size-4" /><span className="sr-only">{label}</span></Button>
      {open && (
        <div ref={panel} className="absolute top-full right-0 z-20 mt-1.5 max-h-[70dvh] min-w-52 overflow-y-auto rounded-card border border-rule bg-surface p-1.5 shadow-pop">
          {shown.map((i) => <MenuButton key={i.label} item={i} close={close} />)}
        </div>
      )}
    </div>
  )
}

/**
 * A dialog, or with `sheet` a panel from the right for longer forms. The native element keeps focus inside,
 * closes on Escape and hands focus back to the button that opened it.
 */
export function Modal({ title, open, onClose, children, sheet }: { title: string; open: boolean; onClose: () => void; children: ReactNode; sheet?: boolean }) {
  const mount = useRef<HTMLDialogElement>(null)
  const latest = useRef(onClose)
  useEffect(() => { latest.current = onClose })
  const close = useCallback(() => latest.current(), [])
  useLayoutEffect(() => {
    const el = mount.current
    if (!open || !el) return
    el.showModal()
    el.querySelector<HTMLElement>('.dialog-body :is(input:not([type="hidden"], .hidden), select, textarea):not(:disabled)')?.focus()
    return () => el.close()
  }, [open])
  if (!open) return null
  return createPortal(
    <dialog ref={mount} aria-label={title}
      // Portals pass React events up to the page that opened them; a dialog's own form must not submit that page's form.
      onSubmit={(e) => e.stopPropagation()}
      onCancel={(e) => { if (e.target === e.currentTarget) { e.preventDefault(); close() } }}
      onClick={(e) => { e.stopPropagation(); if (e.target === e.currentTarget) close() }}
      className={cx('overflow-hidden bg-surface text-ink shadow-pop', sheet
        ? 'sheet fixed inset-y-0 right-0 left-auto m-0 h-dvh max-h-none w-full max-w-2xl'
        : 'dialog m-auto max-h-[90dvh] w-full max-w-2xl rounded-card max-sm:mb-0 max-sm:max-w-none max-sm:rounded-b-none')}>
      <div className={cx('flex flex-col', sheet ? 'h-full' : 'max-h-[90dvh]')}>
        <header className="flex shrink-0 items-center justify-between gap-4 border-b border-rule py-2.5 pr-3 pl-5">
          <h2 className="text-lg font-semibold tracking-tight">{title}</h2>
          <IconButton icon="x" label="Close" onClick={close} />
        </header>
        <div className="dialog-body min-h-0 flex-1 overflow-y-auto p-5">{children}</div>
      </div>
    </dialog>,
    document.body,
  )
}

/** The action row of a dialog. In a dialog it stays in view while a long form scrolls. */
export function DialogFooter({ children, className }: { children: ReactNode; className?: string }) {
  return <div className={cx('z-[1] -mx-5 in-[.dialog-body]:sticky in-[.dialog-body]:-bottom-5 -mb-5 flex flex-wrap items-center justify-end gap-2 border-t border-rule bg-surface px-5 py-3.5 [&>:first-child:not(:last-child)]:mr-auto', className)}>{children}</div>
}

/** Picks field errors out of an RFC 7807 validation problem, matching keys case-insensitively. */
export function fieldErrors(errors: Record<string, string[]> | undefined, field: string) {
  if (!errors) return undefined
  const key = Object.keys(errors).find((k) => k.toLowerCase() === field.toLowerCase())
  return key ? errors[key] : undefined
}
