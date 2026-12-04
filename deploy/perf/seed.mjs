// Fills a tenant with realistic volume through the public API, so the load test measures real query plans.
// Uses the bulk-import endpoints for masters, then creates and posts invoices, stock receipts and project issues.
//
//   node deploy/perf/seed.mjs                      # DEMO tenant on http://localhost:5080
//   BASE_URL=https://staging.example.com TENANT=PERF EMAIL=admin@perf.local PASSWORD=... INVOICES=5000 node deploy/perf/seed.mjs
//
// Never point this at a production tenant: it creates posted documents that can only be cancelled, not deleted.
// Codes carry a run prefix, so running it again adds more data next to the old.

const env = (name, fallback) => process.env[name] ?? fallback
const BASE = env('BASE_URL', 'http://localhost:5080').replace(/\/$/, '') + '/api/v1'
const TENANT = env('TENANT', 'DEMO')
const EMAIL = env('EMAIL', 'admin@demo.local')
const PASSWORD = env('PASSWORD', 'Demo@12345')
const CUSTOMERS = +env('CUSTOMERS', 200)
const MATERIALS = +env('MATERIALS', 300)
const PROJECTS = +env('PROJECTS', 40)
const INVOICES = +env('INVOICES', 2000)
const STOCK_DOCS = +env('STOCK_DOCS', 600)
const CONCURRENCY = +env('CONCURRENCY', 8)
const RUN = env('RUN', Date.now().toString(36).slice(-4).toUpperCase())

let token
async function call(path, init = {}) {
  const headers = { authorization: `Bearer ${token}`, ...(typeof init.body === 'string' ? { 'content-type': 'application/json' } : {}), ...init.headers }
  const response = await fetch(BASE + path, { ...init, headers })
  const text = await response.text()
  if (!response.ok) throw new Error(`${init.method ?? 'GET'} ${path} → ${response.status} ${text.slice(0, 400)}`)
  return text ? JSON.parse(text) : undefined
}
const post = (path, body) => call(path, { method: 'POST', body: JSON.stringify(body ?? {}) })
const list = async (path) => (await call(`${path}${path.includes('?') ? '&' : '?'}pageSize=200`)).items

async function importCsv(path, rows) {
  const csv = rows.map((r) => r.map((v) => (/[",\n]/.test(String(v ?? '')) ? `"${String(v).replace(/"/g, '""')}"` : v ?? '')).join(',')).join('\n')
  const form = new FormData()
  form.append('file', new Blob([csv], { type: 'text/csv' }), 'seed.csv')
  const result = await call(`${path}/import?dryRun=false`, { method: 'POST', body: form })
  if (result.errors.length) throw new Error(`${path} import: ${JSON.stringify(result.errors.slice(0, 5))}`)
  console.log(`  ${path}: ${result.created} created, ${result.skipped} skipped`)
}

/** Runs fn over items with a fixed number of requests in flight, printing progress. */
async function pool(label, items, fn) {
  let next = 0, done = 0, failed = 0
  const started = performance.now()
  await Promise.all(Array.from({ length: CONCURRENCY }, async () => {
    while (next < items.length) {
      const item = items[next++]
      try { await fn(item) } catch (e) { if (failed++ < 3) console.error(`  ${label}: ${e.message}`) }
      if (++done % 100 === 0) process.stdout.write(`\r  ${label}: ${done}/${items.length}`)
    }
  }))
  console.log(`\r  ${label}: ${done - failed}/${items.length} in ${((performance.now() - started) / 1000).toFixed(1)} s${failed ? `, ${failed} failed` : ''}`)
}

const pick = (array, i) => array[i % array.length]
const iso = (d) => d.toISOString().slice(0, 10)
const daysAgo = (n) => iso(new Date(Date.now() - n * 86_400_000))
const states = [['Bengaluru', 'Karnataka'], ['Mysuru', 'Karnataka'], ['Mumbai', 'Maharashtra'], ['Chennai', 'Tamil Nadu'], ['Hyderabad', 'Telangana']]

const login = await fetch(`${BASE}/auth/login`, { method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify({ tenantCode: TENANT, email: EMAIL, password: PASSWORD }) })
if (!login.ok) throw new Error(`Sign-in failed: ${login.status} ${await login.text()}`)
token = (await login.json()).accessToken
console.log(`Seeding ${TENANT} at ${BASE} (run ${RUN})`)

const company = (await list('/companies'))[0]
const store = (await list('/stores')).find((s) => s.companyId === company.id)
if (!store) throw new Error(`Company ${company.code} has no store. Create one first.`)

// Masters, through the bulk import.
const subtypeCode = `PS${RUN}`
const type = await post('/material-types', { code: `PT${RUN}`, name: `Perf type ${RUN}` })
await post('/material-subtypes', { code: subtypeCode, name: `Perf subtype ${RUN}`, parentId: type.id })
await importCsv('/customers', [['Code', 'Legal name', 'City', 'State', 'Payment terms days'],
  ...Array.from({ length: CUSTOMERS }, (_, i) => [`PC${RUN}-${i}`, `Perf Customer ${i} Pvt Ltd`, ...pick(states, i), pick([15, 30, 45, 60], i)])])
await importCsv('/materials', [['Code', 'Name', 'Subtype code', 'Base UOM', 'Tax category', 'Stockable', 'Reorder level', 'Standard rate'],
  ...Array.from({ length: MATERIALS }, (_, i) => [`PM${RUN}-${i}`, `Perf material ${i}`, subtypeCode, 'PCS', 'GST18', 'Yes', i % 4 === 0 ? 500 : '', 50 + (i % 40) * 10])])
await importCsv('/projects', [['Code', 'Name', 'Company code', 'Customer code', 'Start date', 'Budget amount', 'Project status'],
  ...Array.from({ length: PROJECTS }, (_, i) => [`PP${RUN}-${i}`, `Perf project ${i}`, company.code, `PC${RUN}-${i}`, daysAgo(240), 1_000_000 + i * 50_000, 'Active'])])

const customers = (await call(`/customers?search=PC${RUN}&pageSize=${CUSTOMERS}`)).items
const materials = (await call(`/materials?search=PM${RUN}&pageSize=${MATERIALS}`)).items
const projects = (await call(`/projects?search=PP${RUN}&pageSize=${PROJECTS}`)).items
const pcs = materials[0].baseUomId
const gst18 = materials[0].taxCategoryId

// Stock: one receipt per document, two thirds issued to projects.
await pool('stock receipts', Array.from({ length: Math.ceil(STOCK_DOCS / 3) }, (_, i) => i), async (i) => {
  const lines = Array.from({ length: 5 }, (_, l) => ({ materialId: pick(materials, i * 5 + l).id, uomId: pcs, quantity: 200 + l * 10, unitCost: 40 + l }))
  const doc = await post('/stock-documents', { documentType: 2, documentDate: daysAgo(180 - (i % 30)), warehouseId: store.id, referenceNo: `GRN-${RUN}-${i}`, lines })
  await post(`/stock-documents/${doc.id}/post`)
})
await pool('stock issues', Array.from({ length: STOCK_DOCS - Math.ceil(STOCK_DOCS / 3) }, (_, i) => i), async (i) => {
  const lines = Array.from({ length: 3 }, (_, l) => ({ materialId: pick(materials, (i * 3 + l) % (Math.ceil(STOCK_DOCS / 3) * 5)).id, uomId: pcs, quantity: 2 + (l % 3) }))
  const doc = await post('/stock-documents', { documentType: 3, documentDate: daysAgo(150 - (i % 150)), warehouseId: store.id, projectId: pick(projects, i).id, lines })
  await post(`/stock-documents/${doc.id}/post`)
})

// Invoices: spread over the last six months; nine in ten posted, the rest left as drafts.
await pool('invoices', Array.from({ length: INVOICES }, (_, i) => i), async (i) => {
  const lines = Array.from({ length: 1 + (i % 4) }, (_, l) => ({ itemKind: 1, materialId: pick(materials, i + l).id, quantity: 1 + ((i + l) % 9), rate: 500 + ((i * 7 + l) % 50) * 25, discountPercent: l === 0 ? 5 : 0, taxCategoryId: gst18 }))
  const invoice = await post('/invoices', { invoiceDate: daysAgo(i % 180), companyId: company.id, customerId: pick(customers, i).id, projectId: i % 3 === 0 ? pick(projects, i).id : null, lines })
  if (i % 10 === 9) return
  let state = await post(`/invoices/${invoice.id}/submit`)
  if (state.status === 2) state = await post(`/invoices/${invoice.id}/approve`)
  await post(`/invoices/${invoice.id}/post`)
})

console.log('Done.')
