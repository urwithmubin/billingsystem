import { useQuery } from '@tanstack/react-query'
import { useEffect, useRef, useState } from 'react'
import { Link } from 'react-router-dom'
import { api } from '../lib/api'

export type Notification = { kind: string; severity: 'action' | 'warning' | 'info'; title: string; detail: string; link: string }

const tone = { action: 'bg-brand-600', warning: 'bg-amber-500', info: 'bg-slate-400' }
const label = { action: 'To do', warning: 'Attention', info: 'FYI' }

export const useNotifications = () =>
  useQuery({ queryKey: ['notifications'], queryFn: () => api<Notification[]>('/notifications'), refetchInterval: 120_000, staleTime: 60_000 })

export function NotificationList({ items, onPick }: { items: Notification[]; onPick?: () => void }) {
  if (items.length === 0) return <p className="px-1 py-2 text-sm text-slate-500">You're all caught up.</p>
  return (
    <ul className="divide-y divide-slate-100">
      {items.map((n, i) => (
        <li key={i}>
          <Link to={n.link} onClick={onPick} className="flex gap-3 px-1 py-2.5 hover:bg-slate-50">
            <span className={`mt-1.5 h-2 w-2 shrink-0 rounded-full ${tone[n.severity]}`} aria-hidden />
            <span className="text-sm">
              <span className="sr-only">{label[n.severity]}: </span>
              <span className="font-medium text-slate-900">{n.title}</span>
              <span className="block text-slate-500">{n.detail}</span>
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
    document.addEventListener('mousedown', close)
    return () => document.removeEventListener('mousedown', close)
  }, [])
  const count = list.data?.length ?? 0
  return (
    <div ref={ref} className="relative">
      <button type="button" aria-label={`Notifications (${count})`} onClick={() => setOpen(!open)}
        className="relative rounded-md p-2 text-slate-600 hover:bg-slate-100">
        <svg viewBox="0 0 24 24" className="h-5 w-5" fill="none" stroke="currentColor" strokeWidth={1.8}><path d="M6 8a6 6 0 1 1 12 0c0 7 3 8 3 8H3s3-1 3-8M10 20a2 2 0 0 0 4 0" strokeLinecap="round" strokeLinejoin="round" /></svg>
        {count > 0 && <span className="absolute -top-0.5 -right-0.5 rounded-full bg-red-600 px-1.5 text-[10px] font-semibold text-white">{count}</span>}
      </button>
      {open && (
        <div className="absolute right-0 z-40 mt-2 w-80 rounded-lg border border-slate-200 bg-white p-3 shadow-lg">
          <p className="mb-1 px-1 text-xs font-medium tracking-wide text-slate-500 uppercase">Notifications</p>
          <NotificationList items={list.data ?? []} onPick={() => setOpen(false)} />
        </div>
      )}
    </div>
  )
}
