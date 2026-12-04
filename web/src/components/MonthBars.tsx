import { useState } from 'react'
import { money } from '../lib/format'

export type Series = { key: string; label: string; color: string }
type Props = { months: string[]; series: Series[]; values: Record<string, number[]>; title: string }

const monthLabel = (m: string) => new Date(`${m}-01T00:00:00`).toLocaleDateString('en-IN', { month: 'short', year: '2-digit' })
/** Axis labels in one unit for the whole axis (crore, lakh or thousand), chosen from the top tick. */
const axisFormat = (top: number) => (v: number) =>
  v === 0 ? '0' : top >= 1e7 ? `${+(v / 1e7).toFixed(2)} Cr` : top >= 1e5 ? `${+(v / 1e5).toFixed(2)} L` : top >= 1e3 ? `${+(v / 1e3).toFixed(1)}k` : `${v}`

/**
 * Grouped bars per month on one shared axis (same unit, so no second axis). Colors are validated
 * categorical slots; a legend names each series, hover shows exact values, and a table view is one click away.
 */
export function MonthBars({ months, series, values, title }: Props) {
  const [hover, setHover] = useState<number | null>(null)
  const [table, setTable] = useState(false)
  const width = 720, height = 240, left = 48, bottom = 24, top = 8
  const max = Math.max(1, ...series.flatMap((s) => values[s.key]))
  const step = niceStep(max)
  const ceiling = Math.ceil(max / step) * step
  const y = (v: number) => top + (height - top - bottom) * (1 - Math.max(0, v) / ceiling)
  const band = (width - left) / months.length
  const barWidth = Math.min(28, (band * 0.6) / series.length)
  const compact = axisFormat(ceiling)
  const ticks = Array.from({ length: Math.round(ceiling / step) + 1 }, (_, i) => i * step)

  return (
    <figure className="space-y-3">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <figcaption className="text-sm font-medium text-slate-900">{title}</figcaption>
        <div className="flex items-center gap-4 text-xs text-slate-600">
          {series.map((s) => (
            <span key={s.key} className="flex items-center gap-1.5"><span className="h-2.5 w-2.5 rounded-sm" style={{ background: s.color }} />{s.label}</span>
          ))}
          <button type="button" className="text-brand-700 hover:underline" onClick={() => setTable(!table)}>{table ? 'Show chart' : 'Show table'}</button>
        </div>
      </div>
      {table ? (
        <table className="w-full text-sm">
          <thead className="text-left text-xs text-slate-500"><tr><th className="py-1 font-medium">Month</th>{series.map((s) => <th key={s.key} className="py-1 text-right font-medium">{s.label}</th>)}</tr></thead>
          <tbody className="divide-y divide-slate-100">
            {months.map((m, i) => <tr key={m}><td className="py-1">{monthLabel(m)}</td>{series.map((s) => <td key={s.key} className="py-1 text-right tabular-nums">{money(values[s.key][i])}</td>)}</tr>)}
          </tbody>
        </table>
      ) : (
        <div className="relative">
          <svg viewBox={`0 0 ${width} ${height}`} className="w-full" role="img" aria-label={title} onMouseLeave={() => setHover(null)}>
            {ticks.map((t) => (
              <g key={t}>
                <line x1={left} x2={width} y1={y(t)} y2={y(t)} stroke="#e2e8f0" strokeWidth={1} />
                <text x={left - 6} y={y(t) + 4} textAnchor="end" className="fill-slate-500 text-[10px]">{compact(t)}</text>
              </g>
            ))}
            {months.map((m, i) => {
              const x0 = left + band * i + (band - barWidth * series.length - 2 * (series.length - 1)) / 2
              return (
                <g key={m}>
                  {hover === i && <rect x={left + band * i} y={top} width={band} height={height - top - bottom} fill="#f1f5f9" />}
                  {series.map((s, j) => {
                    const v = values[s.key][i]
                    const h = Math.max(0, y(0) - y(v))
                    return <path key={s.key} d={roundedTop(x0 + j * (barWidth + 2), y(0) - h, barWidth, h, Math.min(4, h))} fill={s.color} />
                  })}
                  <text x={left + band * i + band / 2} y={height - 6} textAnchor="middle" className="fill-slate-500 text-[10px]">{monthLabel(m)}</text>
                  <rect x={left + band * i} y={0} width={band} height={height} fill="transparent" onMouseEnter={() => setHover(i)} />
                </g>
              )
            })}
          </svg>
          {hover !== null && (
            <div className="pointer-events-none absolute top-2 rounded-md border border-slate-200 bg-white px-3 py-2 text-xs shadow-md"
              style={{ left: `${Math.min(75, ((left + band * hover + band) / width) * 100)}%` }}>
              <p className="mb-1 font-medium text-slate-900">{monthLabel(months[hover])}</p>
              {series.map((s) => (
                <p key={s.key} className="flex items-center gap-1.5 text-slate-700">
                  <span className="h-2 w-2 rounded-sm" style={{ background: s.color }} />{s.label}: ₹{money(values[s.key][hover])}
                </p>
              ))}
            </div>
          )}
        </div>
      )}
    </figure>
  )
}

function niceStep(max: number) {
  const raw = max / 4
  const power = 10 ** Math.floor(Math.log10(raw))
  return [1, 2, 2.5, 5, 10].map((m) => m * power).find((s) => s >= raw) ?? raw
}

function roundedTop(x: number, y: number, w: number, h: number, r: number) {
  if (h <= 0) return ''
  return `M${x},${y + h}V${y + r}Q${x},${y} ${x + r},${y}H${x + w - r}Q${x + w},${y} ${x + w},${y + r}V${y + h}Z`
}
