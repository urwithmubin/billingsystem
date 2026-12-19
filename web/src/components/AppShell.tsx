import { useEffect, useRef, useState, type ReactNode } from 'react'
import { Link, Outlet, useLocation, useNavigate } from 'react-router-dom'
import { useQueryClient } from '@tanstack/react-query'
import { useAuth } from '../lib/auth'
import { useAccess } from '../lib/access'
import { Button } from './ui'
import { NotificationBell } from './Notifications'
import { useSubscription } from '../lib/subscription'
import { date, today } from '../lib/format'
import { matchLength, navigation, platformNavigation, type NavGroup, type NavItem } from './navigation'
import { Icon } from './Icon'

/** Warns before the trial or subscription ends, and explains read-only mode once it has. */
function SubscriptionBanner() {
  const { data } = useSubscription()
  if (!data?.endsOn) return null
  const daysLeft = Math.round((Date.parse(data.endsOn) - Date.parse(today())) / 86_400_000)
  let text: string | null = null
  let tone = 'border-amber-200 bg-amber-50 text-amber-900'
  if (data.state === 4) {
    text = `Your subscription ended on ${date(data.endsOn)}. Everything is read-only until it is renewed: you can still view and export your data.`
    tone = 'border-red-200 bg-red-50 text-red-800'
  } else if (data.state === 3) {
    text = `Your subscription ended on ${date(data.endsOn)}. Renew by ${date(data.graceEndsOn)} to keep making changes.`
  } else if (daysLeft <= 7) {
    text = `Your ${data.state === 1 ? 'trial' : `${data.planName} plan`} ends ${daysLeft <= 0 ? 'today' : `in ${daysLeft} day${daysLeft === 1 ? '' : 's'}`}.`
  }
  if (!text) return null
  return (
    <div role="status" className={`print:hidden border-b px-4 py-2 text-sm sm:px-6 ${tone}`}>
      {text} <Link to="/setup/subscription" className="font-medium underline">See plan and usage</Link>
    </div>
  )
}

const stored = (key: string) => {
  try { return localStorage.getItem(key) } catch { return null }
}
const store = (key: string, value: string) => {
  try { localStorage.setItem(key, value) } catch { /* private mode: keep the choice for this visit only */ }
}

/** The item for the page you are on: the longest matching path wins, so a parent page is not lit while a sibling is open. */
const bestMatch = (items: NavItem[], pathname: string) =>
  items.map((item) => ({ item, length: matchLength(item, pathname) })).filter((m) => m.length >= 0).sort((a, b) => b.length - a.length)[0]?.item

/** Closes a popover on an outside click or Escape. */
function useDismiss(open: boolean, close: () => void) {
  const ref = useRef<HTMLDivElement>(null)
  useEffect(() => {
    if (!open) return
    const click = (e: MouseEvent) => { if (!ref.current?.contains(e.target as Node)) close() }
    const key = (e: KeyboardEvent) => { if (e.key === 'Escape') close() }
    document.addEventListener('mousedown', click)
    document.addEventListener('keydown', key)
    return () => { document.removeEventListener('mousedown', click); document.removeEventListener('keydown', key) }
  }, [open, close])
  return ref
}

function SubItems({ group, active, onNavigate, flyout }: { group: NavGroup; active?: NavItem; onNavigate: () => void; flyout?: boolean }) {
  const { can } = useAccess()
  return (
    <ul className={flyout ? 'space-y-0.5' : 'space-y-0.5 py-1 pl-[30px]'}>
      {group.items.map((item) => {
        const create = item.create && can(...item.create.permissions) ? item.create : undefined
        return (
          <li key={item.to} className="group/item relative">
            <Link to={item.to} onClick={onNavigate} aria-current={item === active ? 'page' : undefined}
              className={`nav-sub ${item === active ? 'nav-sub-active' : ''} ${create ? 'pr-9' : ''}`}>
              {item.label}
            </Link>
            {create && (
              <Link to={create.to} onClick={onNavigate} aria-label={`New ${(create.label ?? item.label).toLowerCase()}`} title={`New ${(create.label ?? item.label).toLowerCase()}`}
                className={`nav-plus absolute top-1/2 right-1.5 -translate-y-1/2 ${item === active ? 'nav-plus-on' : ''}`}>
                <Icon name="plus" className="size-3.5" />
              </Link>
            )}
          </li>
        )
      })}
    </ul>
  )
}

/** Narrow rail: an icon with a short label per section; sections with pages open a submenu beside the rail on hover or focus. */
function Rail({ groups, current, active }: { groups: NavGroup[]; current?: NavGroup; active?: NavItem }) {
  const [flyout, setFlyout] = useState<{ key: string; top: number } | null>(null)
  const show = (group: NavGroup, el: HTMLElement) => {
    if (group.link) return setFlyout(null)
    const rect = el.getBoundingClientRect()
    const height = 48 + group.items.length * 34
    setFlyout({ key: group.key, top: Math.max(8, Math.min(rect.top, window.innerHeight - height - 8)) })
  }
  return (
    <nav className="sidebar-scroll flex-1 space-y-1 overflow-y-auto px-1.5 py-2" aria-label="Main" onMouseLeave={() => setFlyout(null)}>
      {groups.map((group) => {
        const lit = group === current
        const isOpen = flyout?.key === group.key
        return (
          <div key={group.key} onMouseEnter={(e) => show(group, e.currentTarget)} onFocus={(e) => show(group, e.currentTarget)}
            onBlur={(e) => { if (!e.currentTarget.contains(e.relatedTarget as Node)) setFlyout(null) }}>
            <Link to={group.items[0].to} onClick={() => setFlyout(null)} aria-current={lit && group.link ? 'page' : undefined}
              aria-haspopup={group.link ? undefined : 'menu'} aria-expanded={group.link ? undefined : isOpen}
              className={`rail-tile ${lit ? 'rail-tile-active' : ''} ${isOpen ? 'rail-tile-open' : ''} ${group.link ? '' : 'rail-tile-more'}`}>
              <Icon name={group.icon} className="size-5" />
              <span className="line-clamp-2 w-full px-0.5 text-center">{group.short ?? group.label}</span>
            </Link>
            {isOpen && (
              <div className="nav-flyout fixed left-[76px] z-40 pl-1.5" style={{ top: flyout.top }}>
                <div className="w-56 rounded-lg border border-white/10 bg-sidebar-800 p-1.5 shadow-xl shadow-black/30">
                  <p className="px-2.5 pt-1.5 pb-2 text-[11px] font-semibold tracking-wider text-slate-400 uppercase">{group.label}</p>
                  <SubItems group={group} active={lit ? active : undefined} onNavigate={() => setFlyout(null)} flyout />
                </div>
              </div>
            )}
          </div>
        )
      })}
    </nav>
  )
}

/** Wide menu: labelled sections that expand one at a time and follow the page you are on. */
function Wide({ groups, current, active, onNavigate }: { groups: NavGroup[]; current?: NavGroup; active?: NavItem; onNavigate: () => void }) {
  const [expanded, setExpanded] = useState<string | undefined>(current?.key)
  const [followed, setFollowed] = useState(current?.key)
  if (current && current.key !== followed) {
    setFollowed(current.key)
    setExpanded(current.key)
  }
  return (
    <nav className="sidebar-scroll flex-1 space-y-0.5 overflow-y-auto px-2.5 py-3" aria-label="Main">
      {groups.map((group) => {
        const lit = group === current
        if (group.link) {
          return (
            <Link key={group.key} to={group.items[0].to} onClick={onNavigate} aria-current={lit ? 'page' : undefined}
              className={`nav-row ${lit ? 'nav-row-active' : ''}`}>
              <Icon name={group.icon} />
              <span className="truncate">{group.label}</span>
            </Link>
          )
        }
        const isOpen = expanded === group.key
        return (
          <div key={group.key}>
            <button type="button" onClick={() => setExpanded(isOpen ? undefined : group.key)} aria-expanded={isOpen}
              className={`nav-row w-full ${lit ? 'nav-row-lit' : ''}`}>
              <Icon name={group.icon} />
              <span className="flex-1 truncate text-left">{group.label}</span>
              <Icon name="chevron" className={`size-3.5 opacity-60 transition-transform duration-200 ${isOpen ? 'rotate-90' : ''}`} />
            </button>
            <div className={`grid transition-[grid-template-rows] duration-200 ease-out ${isOpen ? 'grid-rows-[1fr]' : 'grid-rows-[0fr]'}`}>
              <div className="overflow-hidden" inert={!isOpen}>
                <SubItems group={group} active={lit ? active : undefined} onNavigate={onNavigate} />
              </div>
            </div>
          </div>
        )
      })}
    </nav>
  )
}

/** Header search: jump to any page in the menu. Press "/" anywhere to focus it. */
function PageFinder({ groups }: { groups: NavGroup[] }) {
  const navigate = useNavigate()
  const [term, setTerm] = useState('')
  const [open, setOpen] = useState(false)
  const [pick, setPick] = useState(0)
  const input = useRef<HTMLInputElement>(null)
  const ref = useDismiss(open, () => setOpen(false))
  useEffect(() => {
    const key = (e: KeyboardEvent) => {
      const target = e.target as HTMLElement
      if (e.key === '/' && !['INPUT', 'TEXTAREA', 'SELECT'].includes(target.tagName) && !target.isContentEditable) {
        e.preventDefault()
        input.current?.focus()
      }
    }
    document.addEventListener('keydown', key)
    return () => document.removeEventListener('keydown', key)
  }, [])
  const q = term.trim().toLowerCase()
  const results = q
    ? groups.flatMap((g) => g.items.map((item) => ({ item, group: g }))).filter(({ item, group }) => `${item.label} ${group.label}`.toLowerCase().includes(q)).slice(0, 8)
    : []
  const go = (to: string) => { navigate(to); setTerm(''); setOpen(false); input.current?.blur() }
  return (
    <div ref={ref} className="relative hidden w-full max-w-xs md:block">
      <Icon name="search" className="pointer-events-none absolute top-1/2 left-3 size-4 -translate-y-1/2 text-slate-400" />
      <input ref={input} value={term} placeholder="Search pages ( / )" aria-label="Search pages" role="combobox" aria-expanded={open && results.length > 0}
        onChange={(e) => { setTerm(e.target.value); setPick(0); setOpen(true) }} onFocus={() => setOpen(true)}
        onKeyDown={(e) => {
          if (e.key === 'ArrowDown') { e.preventDefault(); setPick((p) => Math.min(p + 1, results.length - 1)) }
          if (e.key === 'ArrowUp') { e.preventDefault(); setPick((p) => Math.max(p - 1, 0)) }
          if (e.key === 'Enter' && results[pick]) go(results[pick].item.to)
        }}
        className="w-full rounded-md border border-transparent bg-slate-100 py-1.5 pr-3 pl-9 text-sm transition placeholder:text-slate-400 hover:bg-slate-200/70 focus:border-accent-500 focus:bg-white focus:ring-2 focus:ring-accent-100 focus:outline-none" />
      {open && q && (
        <ul role="listbox" className="absolute top-full right-0 left-0 z-40 mt-1 overflow-hidden rounded-lg border border-slate-200 bg-white py-1 shadow-lg">
          {results.length === 0 && <li className="px-3 py-2 text-sm text-slate-500">No pages match.</li>}
          {results.map(({ item, group }, i) => (
            <li key={item.to} role="option" aria-selected={i === pick}>
              <button type="button" onMouseEnter={() => setPick(i)} onClick={() => go(item.to)}
                className={`flex w-full items-center gap-2.5 px-3 py-2 text-left text-sm ${i === pick ? 'bg-accent-50 text-accent-700' : 'text-slate-700'}`}>
                <Icon name={group.icon} className="size-4 shrink-0 text-slate-400" />
                <span className="flex-1 truncate">{item.label}</span>
                {!group.link && <span className="text-xs text-slate-400">{group.label}</span>}
              </button>
            </li>
          ))}
        </ul>
      )}
    </div>
  )
}

function Popover({ label, button, children, buttonClass, align = 'right' }: { label: string; button: ReactNode; children: (close: () => void) => ReactNode; buttonClass: string; align?: 'right' | 'left' }) {
  const [open, setOpen] = useState(false)
  const close = () => setOpen(false)
  const ref = useDismiss(open, close)
  return (
    <div ref={ref} className="relative">
      <button type="button" aria-label={label} title={label} aria-expanded={open} aria-haspopup="menu" onClick={() => setOpen(!open)} className={buttonClass}>{button}</button>
      {open && <div className={`absolute top-full z-40 mt-2 min-w-52 rounded-lg border border-slate-200 bg-white py-1.5 shadow-lg ${align === 'right' ? 'right-0' : 'left-0'}`}>{children(close)}</div>}
    </div>
  )
}

const menuLink = 'flex items-center whitespace-nowrap gap-2.5 px-3.5 py-2 text-sm text-slate-700 hover:bg-slate-50 hover:text-accent-700'

export function AppShell() {
  const { user, logout } = useAuth()
  const { can } = useAccess()
  const { includes } = useSubscription()
  const queryClient = useQueryClient()
  const { pathname } = useLocation()
  const [open, setOpen] = useState(false)
  const [wide, setWide] = useState(() => stored('nav.wide') === '1')
  const groups = (user?.isPlatformAdmin ? platformNavigation : navigation)
    .map((g) => ({ ...g, items: g.items.filter((i) => includes(i.feature) && (!i.permissions || can(...i.permissions))) }))
    .filter((g) => g.items.length > 0)
  const active = bestMatch(groups.flatMap((g) => g.items), pathname)
  const current = groups.find((g) => active && g.items.includes(active))
  const creates = groups.flatMap((g) => g.items.filter((i) => i.create && can(...i.create.permissions)).map((i) => ({ ...i.create!, group: g })))
  const settings = groups.find((g) => g.key === 'settings')
  const close = () => setOpen(false)
  const toggleWide = () => setWide((w) => { store('nav.wide', w ? '0' : '1'); return !w })
  const initials = (user?.displayName ?? '?').split(/\s+/).map((w) => w[0]).slice(0, 2).join('').toUpperCase()
  // The phone drawer always shows the labelled menu.
  const showWide = wide || open

  return (
    <div className={`min-h-screen lg:grid ${wide ? 'lg:grid-cols-[248px_1fr]' : 'lg:grid-cols-[76px_1fr]'} print:block`}>
      <aside className={`sidebar print:hidden fixed inset-y-0 left-0 z-30 flex flex-col transition-transform duration-200 lg:sticky lg:top-0 lg:h-screen lg:translate-none ${showWide ? 'w-62' : 'w-[76px]'} ${open ? 'translate-x-0' : '-translate-x-full'}`}>
        <Link to="/" onClick={close} className={`flex h-14 shrink-0 items-center gap-2.5 border-b border-white/5 ${showWide ? 'px-4' : 'justify-center'}`} title="Home">
          <span className="grid size-9 shrink-0 place-items-center rounded-xl bg-gradient-to-br from-accent-400 to-accent-600 text-sm font-bold text-white shadow-md shadow-black/20">B</span>
          {showWide && <span className="truncate text-[15px] font-semibold tracking-tight text-white">Billing Platform</span>}
        </Link>
        {showWide
          ? <Wide groups={groups} current={current} active={active} onNavigate={close} />
          : <Rail groups={groups} current={current} active={active} />}
        <button type="button" onClick={toggleWide} aria-label={wide ? 'Collapse menu' : 'Expand menu'} title={wide ? 'Collapse menu' : 'Expand menu'}
          className={`hidden h-11 shrink-0 items-center gap-2.5 border-t border-white/5 text-xs text-slate-400 transition hover:bg-white/5 hover:text-white lg:flex ${wide ? 'px-5' : 'justify-center'}`}>
          <Icon name={wide ? 'collapse' : 'expand'} className="size-4" />
          {wide && 'Collapse'}
        </button>
      </aside>
      {open && <div className="fixed inset-0 z-20 bg-slate-900/40 backdrop-blur-[1px] lg:hidden" onClick={close} />}

      <div className="flex min-w-0 flex-col">
        <header className="print:hidden sticky top-0 z-10 flex h-14 items-center gap-3 border-b border-slate-200 bg-white/95 px-3 backdrop-blur sm:px-5">
          <Button variant="ghost" className="lg:hidden" onClick={() => setOpen(true)} aria-label="Open navigation">☰</Button>
          <button type="button" onClick={() => queryClient.invalidateQueries()} aria-label="Refresh data" title="Refresh data" className="top-icon hidden sm:grid">
            <Icon name="refresh" className="size-[18px]" />
          </button>
          <PageFinder groups={groups} />
          <nav aria-label="Breadcrumb" className="hidden min-w-0 items-center gap-1.5 text-sm xl:flex">
            {current && active && !current.link && <><span className="truncate text-slate-500">{current.label}</span><Icon name="chevron" className="size-3 shrink-0 text-slate-300" /></>}
            {active && <span className="truncate font-medium text-slate-800">{active.label}</span>}
          </nav>
          <div className="ml-auto flex items-center gap-1.5 sm:gap-2">
            <span className="mr-1 hidden max-w-48 truncate text-sm text-slate-600 lg:inline" title="Organisation">{user?.tenantName}</span>
            {creates.length > 0 && (
              <Popover label="Quick create" buttonClass="grid size-8 place-items-center rounded-md bg-accent-500 text-white shadow-sm transition hover:bg-accent-600"
                button={<Icon name="plus" className="size-[18px]" />}>
                {(done) => (
                  <>
                    <p className="px-3.5 pt-1 pb-1.5 text-[11px] font-semibold tracking-wider text-slate-400 uppercase">Quick create</p>
                    {creates.map((c) => (
                      <Link key={c.to} to={c.to} onClick={done} className={menuLink}>
                        <Icon name={c.group.icon} className="size-4 text-slate-400" /> New {(c.label ?? '').toLowerCase()}
                      </Link>
                    ))}
                  </>
                )}
              </Popover>
            )}
            <NotificationBell />
            {settings && (
              <Link to={settings.items[0].to} aria-label="Settings" title="Settings" className={`top-icon ${current === settings ? 'text-accent-600' : ''}`}>
                <Icon name="gear" className="size-[18px]" />
              </Link>
            )}
            <Popover label="Your profile" buttonClass="grid size-8 place-items-center rounded-full bg-slate-200 text-xs font-semibold text-slate-700 ring-2 ring-transparent transition hover:ring-accent-300"
              button={initials}>
              {(done) => (
                <>
                  <div className="border-b border-slate-100 px-3.5 pt-1 pb-2.5">
                    <p className="truncate text-sm font-medium text-slate-900">{user?.displayName}</p>
                    <p className="truncate text-xs text-slate-500">{user?.email}</p>
                  </div>
                  <Link to="/account" onClick={done} className={menuLink}><Icon name="user" className="size-4 text-slate-400" /> My account</Link>
                  <button type="button" onClick={() => { done(); logout() }} className={`${menuLink} w-full text-left`}><Icon name="x" className="size-4 text-slate-400" /> Sign out</button>
                </>
              )}
            </Popover>
          </div>
        </header>
        <SubscriptionBanner />
        <main className="mx-auto w-full max-w-6xl flex-1 p-4 sm:p-6 print:max-w-none print:p-0">
          <Outlet />
        </main>
      </div>
    </div>
  )
}
