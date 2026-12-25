import { useQuery } from '@tanstack/react-query'
import { useEffect, useRef, useState } from 'react'
import { Link } from 'react-router-dom'
import { api } from '../lib/api'
import { Icon } from './Icon'

export type Notification = { kind: string; severity: 'action' | 'warning' | 'info'; title: string; detail: string; link: string }

const mark = { action: ['check', 'text-accent-600'], warning: ['warning', 'text-warn'], info: ['info', 'text-muted'] } as const
const label = { action: 'To do', warning: 'Attention', info: 'FYI' }

export const useNotifications = () =>
  useQuery({ queryKey: ['notifications'], queryFn: () => api<Notification[]>('/notifications'), refetchInterval: 120_000, staleTime: 60_000 })

export function NotificationList({ items, onPick }: { items: Notification[]; onPick?: () => void }) {
  if (items.length === 0) return <p className="py-2 text-sm text-muted">You're all caught up.</p>
  return (
    <ul className="divide-y divide-rule">
      {items.map((n, i) => (
        <li key={i}>
          <Link to={n.link} onClick={onPick} className="-mx-2 flex gap-2.5 rounded-control px-2 py-2.5 transition-colors hover:bg-sunken">
            <Icon name={mark[n.severity][0]} className={`mt-0.5 size-4 shrink-0 ${mark[n.severity][1]}`} />
            <span className="min-w-0 text-sm">
              <span className="sr-only">{label[n.severity]}: </span>
              <span className="font-medium text-ink">{n.title}</span>
              <span className="block text-muted">{n.detail}</span>
            </span>
          </Link>
        </li>
      ))}
    </ul>
  )
}

/** Header bell: reminders worked out by the API for what this user can act on. */
export function NotificationBell() {
  const list = useNotifications()
  const [open, setOpen] = useState(false)
  const ref = useRef<HTMLDivElement>(null)
  useEffect(() => {
    const close = (e: MouseEvent) => { if (!ref.current?.contains(e.target as Node)) setOpen(false) }
    const key = (e: KeyboardEvent) => { if (e.key === 'Escape') setOpen(false) }
    document.addEventListener('mousedown', close)
    document.addEventListener('keydown', key)
    return () => { document.removeEventListener('mousedown', close); document.removeEventListener('keydown', key) }
  }, [])
  const count = list.data?.length ?? 0
  return (
    <div ref={ref} className="relative">
      <button type="button" aria-label={`Notifications (${count})`} onClick={() => setOpen(!open)}
        aria-expanded={open} className="top-icon relative">
        <svg viewBox="0 0 24 24" className="size-[18px]" fill="none" stroke="currentColor" strokeWidth={1.8} aria-hidden="true"><path d="M6 8a6 6 0 1 1 12 0c0 7 3 8 3 8H3s3-1 3-8M10 20a2 2 0 0 0 4 0" strokeLinecap="round" strokeLinejoin="round" /></svg>
        {count > 0 && <span className="absolute -top-0.5 -right-0.5 rounded-full bg-fill-bad px-1 text-[10px] leading-4 tabular-nums font-semibold text-white">{count}</span>}
      </button>
      {open && (
        <div className="absolute right-0 z-40 mt-2 max-h-[70dvh] w-88 max-w-[calc(100vw-1.5rem)] overflow-y-auto rounded-card border border-rule bg-surface p-4 max-sm:fixed max-sm:inset-x-3 max-sm:top-14 max-sm:w-auto shadow-pop">
          <p className="mb-1 text-[15px] font-semibold text-ink">Notifications</p>
          <NotificationList items={list.data ?? []} onPick={() => setOpen(false)} />
        </div>
      )}
    </div>
  )
}
