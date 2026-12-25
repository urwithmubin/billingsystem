import { useQuery } from '@tanstack/react-query'
import { api } from '../lib/api'
import { useCompanyLogo } from '../lib/companyLogo'

type Item = { companyId: string; legalName: string; hasLogo: boolean }

/**
 * Logo and name at the top of a printed report; hidden on screen. Reports cover every company the user can see, so
 * each of them is named. Nothing is added until one of them has a logo.
 */
export function Letterhead() {
  const companies = useQuery({ queryKey: ['companies', 'letterheads'], queryFn: () => api<Item[]>('/companies/letterheads'), staleTime: 5 * 60_000 }).data
  if (!companies?.some((c) => c.hasLogo)) return null
  return (
    <div className="mb-4 hidden flex-wrap items-center gap-x-8 gap-y-3 border-b border-rule-strong pb-3 print:flex">
      {companies.map((c) => <Company key={c.companyId} {...c} />)}
    </div>
  )
}

function Company({ companyId, legalName, hasLogo }: Item) {
  const logo = useCompanyLogo(hasLogo ? companyId : undefined).data
  return (
    <div className="flex items-center gap-3">
      {logo && <img src={logo} alt="" className="max-h-12 max-w-40 object-contain" />}
      <span className="font-semibold text-ink">{legalName}</span>
    </div>
  )
}
