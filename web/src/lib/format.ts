/** Indian-grouped numbers: 1,50,000.00 */
export const money = (v: number | null | undefined) =>
  v == null ? '–' : Number(v).toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 })

export const qty = (v: number | null | undefined) => (v == null ? '–' : Number(v).toLocaleString('en-IN', { maximumFractionDigits: 6 }))

export const date = (v: string | null | undefined) => (v ? new Date(v).toLocaleDateString('en-IN', { day: '2-digit', month: 'short', year: 'numeric' }) : '–')

export const today = () => new Date().toLocaleDateString('en-CA')

/** "1 user", "2 users". Pass the plural when it is not the word plus s. */
export const count = (n: number, one: string, many = `${one}s`) => `${n.toLocaleString('en-IN')} ${n === 1 ? one : many}`

/** Adds days to a date in the API's form: "2026-12-28". */
export function addDays(day: string, days: number) {
  const d = new Date(`${day}T00:00:00Z`)
  d.setUTCDate(d.getUTCDate() + days)
  return d.toISOString().slice(0, 10)
}
