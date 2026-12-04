// Read-heavy load test: virtual users sign in and hit the busiest screens (dashboard, invoice list and detail,
// stock balances, reports, notifications) for a fixed time. Prints latency percentiles per route and, when the API
// runs with Diagnostics:QueryHeaders=true, the database commands each request ran.
//
//   node deploy/perf/load.mjs                                  # 20 users for 30 s against http://localhost:5080
//   BASE_URL=https://staging.example.com TENANT=PERF EMAIL=... PASSWORD=... USERS=50 SECONDS=120 node deploy/perf/load.mjs
//
// Targets (docs/operations.md): p95 under 500 ms for lists and detail pages, under 1.5 s for the dashboard and
// reports, and no errors. The script exits with code 1 when a target is missed, so it can gate a release.

const env = (name, fallback) => process.env[name] ?? fallback
const BASE = env('BASE_URL', 'http://localhost:5080').replace(/\/$/, '') + '/api/v1'
const TENANT = env('TENANT', 'DEMO')
const EMAIL = env('EMAIL', 'admin@demo.local')
const PASSWORD = env('PASSWORD', 'Demo@12345')
const USERS = +env('USERS', 20)
const SECONDS = +env('SECONDS', 30)

const login = await fetch(`${BASE}/auth/login`, { method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify({ tenantCode: TENANT, email: EMAIL, password: PASSWORD }) })
if (!login.ok) throw new Error(`Sign-in failed: ${login.status} ${await login.text()}`)
const headers = { authorization: `Bearer ${(await login.json()).accessToken}` }

const get = async (path) => (await fetch(BASE + path, { headers })).json()
const invoiceIds = (await get('/invoices?pageSize=200')).items.map((i) => i.id)
const customerIds = (await get('/customers?pageSize=200')).items.map((c) => c.id)
if (!invoiceIds.length) throw new Error('No invoices: run deploy/perf/seed.mjs first.')
const pick = (array) => array[Math.floor(Math.random() * array.length)]
const today = new Date().toISOString().slice(0, 10)

// Weighted mix, roughly what a busy finance and store team does.
const routes = [
  { name: 'dashboard', weight: 3, slow: true, path: () => '/dashboard' },
  { name: 'notifications', weight: 4, path: () => '/notifications' },
  { name: 'invoice list', weight: 8, path: () => `/invoices?page=${1 + Math.floor(Math.random() * 5)}&pageSize=25` },
  { name: 'invoice search', weight: 3, path: () => `/invoices?search=${pick(['INV', 'Perf', '2026', 'Customer 1'])}&pageSize=25` },
  { name: 'invoice detail', weight: 8, path: () => `/invoices/${pick(invoiceIds)}` },
  { name: 'customer list', weight: 4, path: () => '/customers?search=Perf&pageSize=25' },
  { name: 'customer statement', weight: 2, slow: true, path: () => `/reports/customer-statement?customerId=${pick(customerIds)}` },
  { name: 'receivables ageing', weight: 2, slow: true, path: () => '/receivables/ageing' },
  { name: 'stock balances', weight: 5, path: () => '/stock-balances?pageSize=50' },
  { name: 'stock movements', weight: 3, path: () => '/stock-movements?pageSize=50' },
  { name: 'project finance', weight: 2, slow: true, path: () => '/reports/project-finance' },
  { name: 'invoice register (month)', weight: 2, slow: true, path: () => `/reports/invoice-register?from=${today.slice(0, 8)}01&to=${today}` },
]
const bag = routes.flatMap((r) => Array(r.weight).fill(r))
const stats = new Map(routes.map((r) => [r.name, { route: r, times: [], commands: [], errors: 0, firstError: null }]))

const end = Date.now() + SECONDS * 1000
await Promise.all(Array.from({ length: USERS }, async () => {
  while (Date.now() < end) {
    const route = pick(bag)
    const s = stats.get(route.name)
    const started = performance.now()
    try {
      const response = await fetch(BASE + route.path(), { headers })
      await response.arrayBuffer()
      s.times.push(performance.now() - started)
      if (response.headers.has('x-db-commands')) s.commands.push(+response.headers.get('x-db-commands'))
      if (!response.ok) { s.errors++; s.firstError ??= `${response.status} ${route.path()}` }
    } catch (e) {
      s.errors++
      s.firstError ??= e.message
    }
  }
}))

const pct = (sorted, p) => sorted.length ? sorted[Math.min(sorted.length - 1, Math.floor(sorted.length * p))] : 0
const ms = (v) => `${Math.round(v)} ms`
let total = 0, failed = false
console.log(`\n${USERS} users, ${SECONDS} s, ${BASE}\n`)
console.log('| Route | Requests | p50 | p95 | p99 | DB commands | Errors |')
console.log('| --- | ---: | ---: | ---: | ---: | ---: | ---: |')
for (const s of stats.values()) {
  const t = s.times.sort((a, b) => a - b)
  total += t.length
  const target = s.route.slow ? 1500 : 500
  const p95 = pct(t, 0.95)
  if (p95 > target || s.errors) failed = true
  const commands = s.commands.length ? Math.max(...s.commands) : '–'
  console.log(`| ${s.route.name} | ${t.length} | ${ms(pct(t, 0.5))} | ${ms(p95)}${p95 > target ? ' ⚠' : ''} | ${ms(pct(t, 0.99))} | ${commands} | ${s.errors}${s.firstError ? ` (${s.firstError})` : ''} |`)
}
console.log(`\n${total} requests, ${(total / SECONDS).toFixed(0)} per second. ${failed ? 'Some targets were missed.' : 'All targets met.'}`)
process.exit(failed ? 1 : 0)
