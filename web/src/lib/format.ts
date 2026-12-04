/** Indian-grouped numbers: 1,50,000.00 */
export const money = (v: number | null | undefined) =>
  v == null ? '–' : Number(v).toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 })

export const qty = (v: number | null | undefined) => (v == null ? '–' : Number(v).toLocaleString('en-IN', { maximumFractionDigits: 6 }))

export const date = (v: string | null | undefined) => (v ? new Date(v).toLocaleDateString('en-IN', { day: '2-digit', month: 'short', year: 'numeric' }) : '–')

export const today = () => new Date().toLocaleDateString('en-CA')
