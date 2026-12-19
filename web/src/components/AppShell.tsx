import { useState } from 'react'
import { Link, NavLink, Outlet, useLocation } from 'react-router-dom'
import { useAuth } from '../lib/auth'
import { useAccess } from '../lib/access'
import { Button } from './ui'
import { NotificationBell } from './Notifications'
import { useSubscription } from '../lib/subscription'
import { date, today } from '../lib/format'
import { Icon, matches, navigation, platformNavigation, type NavGroup } from './navigation'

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

function NavEntry({ to, label, icon, collapsed, onNavigate }: { to: string; label: string; icon: NavGroup['icon']; collapsed: boolean; onNavigate: () => void }) {
  return (
    <NavLink
      to={to}
      end={to === '/'}
      onClick={onNavigate}
      title={collapsed ? label : undefined}
      className={({ isActive }) => `nav-row ${isActive ? 'nav-row-active' : ''} ${collapsed ? 'justify-center' : ''}`}
    >
      <Icon name={icon} />
      {!collapsed && <span className="truncate">{label}</span>}
    </NavLink>
  )
}

function SubItems({ group, pathname, onNavigate, flyout }: { group: NavGroup; pathname: string; onNavigate: () => void; flyout?: boolean }) {
  const { can } = useAccess()
  // The longest matching path wins, so a parent page is not lit while one of its siblings is open.
  const active = group.items.filter((i) => matches(i.to, pathname)).sort((a, b) => b.to.length - a.to.length)[0]
  return (
    <ul className={flyout ? 'space-y-0.5' : 'space-y-0.5 py-1 pl-[30px]'}>
      {group.items.map((item) => (
        <li key={item.to} className="group/item relative">
          <Link to={item.to} onClick={onNavigate} aria-current={item === active ? 'page' : undefined}
            className={`nav-sub ${item === active ? 'nav-sub-active' : ''} ${item.create && can(...item.create.permissions) ? 'pr-8' : ''}`}>
            {item.label}
          </Link>
          {item.create && can(...item.create.permissions) && (
            <Link to={item.create.to} onClick={onNavigate} aria-label={`New ${item.label.toLowerCase().replace(/s$/, '')}`} title="Create new"
              className="nav-plus absolute top-1/2 right-1.5 -translate-y-1/2">
              <Icon name="plus" className="size-3.5" />
            </Link>
          )}
        </li>
      ))}
    </ul>
  )
}

export function AppShell() {
  const { user, logout } = useAuth()
  const { can } = useAccess()
  const { includes } = useSubscription()
  const { pathname } = useLocation()
  const [open, setOpen] = useState(false)
  const [collapsed, setCollapsed] = useState(() => stored('nav.collapsed') === '1')
  const groups = (user?.isPlatformAdmin ? platformNavigation : navigation)
    .map((g) => ({ ...g, items: g.items.filter((i) => includes(i.feature) && (!i.permissions || can(...i.permissions))) }))
    .filter((g) => g.items.length > 0)
  const current = groups.find((g) => g.items.some((i) => matches(i.to, pathname)))
  // One section is expanded at a time; it follows the page you are on until you pick another.
  const [expanded, setExpanded] = useState<string | undefined>(current?.key)
  const [followed, setFollowed] = useState(current?.key)
  if (current && current.key !== followed) {
    setFollowed(current.key)
    setExpanded(current.key)
  }
  const currentItem = current?.items.filter((i) => matches(i.to, pathname)).sort((a, b) => b.to.length - a.to.length)[0]
  const close = () => setOpen(false)
  const toggleCollapsed = () => setCollapsed((c) => { store('nav.collapsed', c ? '0' : '1'); return !c })
  // The narrow rail is a desktop-only mode; the phone drawer always shows labels.
  const rail = collapsed && !open

  return (
    <div className={`min-h-screen lg:grid ${collapsed ? 'lg:grid-cols-[64px_1fr]' : 'lg:grid-cols-[248px_1fr]'} transition-[grid-template-columns] duration-200 print:block`}>
      <aside
        className={`sidebar print:hidden fixed inset-y-0 left-0 z-30 flex w-62 transform flex-col transition-[transform,width] duration-200 lg:sticky lg:top-0 lg:h-screen lg:translate-x-0 ${rail ? 'lg:w-16' : ''} ${open ? 'translate-x-0' : '-translate-x-full'}`}
      >
        <div className={`flex h-14 shrink-0 items-center gap-2.5 border-b border-white/5 ${rail ? 'lg:justify-center lg:px-0' : ''} px-4`}>
          <span className="grid size-8 shrink-0 place-items-center rounded-lg bg-gradient-to-br from-accent-400 to-accent-600 text-sm font-bold text-white shadow-md shadow-black/20">B</span>
          <span className={`truncate text-[15px] font-semibold tracking-tight text-white ${rail ? 'lg:hidden' : ''}`}>Billing Platform</span>
        </div>
        <nav className={`flex-1 space-y-0.5 px-2.5 py-3 ${rail ? 'lg:overflow-visible' : 'overflow-y-auto'} sidebar-scroll`} aria-label="Main">
          {groups.map((group) => {
                        const lit = group === current
            if (group.link) return <NavEntry key={group.key} to={group.items[0].to} label={group.label} icon={group.icon} collapsed={rail} onNavigate={close} />
            const isOpen = expanded === group.key && !rail
            return (
              <div key={group.key} className="group/nav relative">
                <button
                  type="button"
                  onClick={() => (rail ? undefined : setExpanded(isOpen ? undefined : group.key))}
                  aria-expanded={rail ? undefined : isOpen}
                  aria-haspopup={rail ? 'menu' : undefined}
                  className={`nav-row w-full ${lit ? 'nav-row-lit' : ''} ${rail ? 'justify-center' : ''}`}
                >
                  <Icon name={group.icon} />
                  {!rail && (
                    <>
                      <span className="flex-1 truncate text-left">{group.label}</span>
                      <Icon name="chevron" className={`size-3.5 opacity-60 transition-transform duration-200 ${isOpen ? 'rotate-90' : ''}`} />
                    </>
                  )}
                </button>
                {rail ? (
                  <div className="nav-flyout invisible absolute top-0 left-full z-40 pl-2 opacity-0 transition duration-150 group-focus-within/nav:visible group-focus-within/nav:opacity-100 group-hover/nav:visible group-hover/nav:opacity-100">
                    <div className="w-56 rounded-lg border border-white/10 bg-sidebar-800 p-1.5 shadow-xl shadow-black/30">
                      <p className="px-2.5 pt-1 pb-1.5 text-[11px] font-semibold tracking-wider text-slate-400 uppercase">{group.label}</p>
                      <SubItems group={group} pathname={pathname} onNavigate={close} flyout />
                    </div>
                  </div>
                ) : (
                  <div className={`grid transition-[grid-template-rows] duration-200 ease-out ${isOpen ? 'grid-rows-[1fr]' : 'grid-rows-[0fr]'}`}>
                    <div className="overflow-hidden" inert={!isOpen}>
                      <SubItems group={group} pathname={pathname} onNavigate={close} />
                    </div>
                  </div>
                )}
              </div>
            )
          })}
        </nav>
        <button type="button" onClick={toggleCollapsed} aria-label={collapsed ? 'Expand menu' : 'Collapse menu'} title={collapsed ? 'Expand menu' : 'Collapse menu'}
          className={`hidden h-11 shrink-0 items-center gap-2.5 border-t border-white/5 px-5 text-xs text-slate-400 transition hover:bg-white/5 hover:text-white lg:flex ${collapsed ? 'justify-center px-0' : ''}`}>
          <Icon name="collapse" className={`size-4 transition-transform duration-200 ${collapsed ? 'rotate-180' : ''}`} />
          {!collapsed && 'Collapse'}
        </button>
      </aside>
      {open && <div className="fixed inset-0 z-20 bg-slate-900/40 backdrop-blur-[1px] lg:hidden" onClick={close} />}

      <div className="flex min-w-0 flex-col">
        <header className="print:hidden sticky top-0 z-10 flex h-14 items-center justify-between gap-4 border-b border-slate-200 bg-white/90 px-4 backdrop-blur sm:px-6">
          <div className="flex min-w-0 items-center gap-2">
            <Button variant="ghost" className="lg:hidden" onClick={() => setOpen(true)} aria-label="Open navigation">☰</Button>
            <nav aria-label="Breadcrumb" className="flex min-w-0 items-center gap-1.5 text-sm">
              <span className="truncate text-slate-500">{user?.tenantName}</span>
              {current && currentItem && (
                <>
                  <Icon name="chevron" className="size-3 shrink-0 text-slate-300" />
                  {!current.link && <><span className="hidden truncate text-slate-500 sm:inline">{current.label}</span><Icon name="chevron" className="hidden size-3 shrink-0 text-slate-300 sm:inline" /></>}
                  <span className="truncate font-medium text-slate-800">{currentItem.label}</span>
                </>
              )}
            </nav>
          </div>
          <div className="flex items-center gap-3">
            <NotificationBell />
            <Link to="/account" className="hidden text-sm text-slate-700 hover:text-brand-700 hover:underline sm:inline" title="My account">{user?.displayName}</Link>
            <Button variant="secondary" onClick={logout}>Sign out</Button>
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
