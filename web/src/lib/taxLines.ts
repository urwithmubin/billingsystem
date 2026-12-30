type Tax = { lineNo: number; kind: 1 | 2; code: string; name: string; rate: number; amount: number }

/** "CGST9" and "CGST14" print in one CGST column. */
const family = (code: string) => code.replace(/[\d.]+$/, '') || code

/** Added taxes grouped for a printed table: one column for each kind of tax, with its rate when every line has the same. */
export function taxColumns(taxLines: Tax[]) {
  const added = taxLines.filter((t) => t.kind === 1)
  return [...new Set(added.map((t) => family(t.code)))].map((name) => {
    const own = added.filter((t) => family(t.code) === name)
    const rates = [...new Set(own.map((t) => t.rate))]
    const on = (lineNos: number[]) => own.filter((t) => lineNos.includes(t.lineNo))
    return {
      name,
      rate: rates.length === 1 ? rates[0] : null,
      amount: (lineNos: number[]) => on(lineNos).reduce((s, t) => s + t.amount, 0),
      lineRate: (lineNo: number) => on([lineNo])[0]?.rate ?? null,
      total: own.reduce((s, t) => s + t.amount, 0),
    }
  })
}

/** Total of each tax at each rate, in the order they first appear. */
export function taxTotals(taxLines: Tax[], kind: 1 | 2) {
  const totals = new Map<string, { label: string; amount: number }>()
  for (const t of taxLines.filter((x) => x.kind === kind)) {
    const label = kind === 1 ? `${family(t.code)} ${t.rate}%` : `Less ${t.name}${t.name.includes('%') ? '' : ` ${t.rate}%`}`
    const row = totals.get(t.code) ?? { label, amount: 0 }
    row.amount += t.amount
    totals.set(t.code, row)
  }
  return [...totals.values()]
}
