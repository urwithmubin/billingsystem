import type { Address } from './types'

/** GST state codes, by the state names people type. */
const stateCodes: Record<string, string> = {
  'jammu and kashmir': '01', 'himachal pradesh': '02', punjab: '03', chandigarh: '04', uttarakhand: '05', haryana: '06', delhi: '07', 'new delhi': '07',
  rajasthan: '08', 'uttar pradesh': '09', bihar: '10', sikkim: '11', 'arunachal pradesh': '12', nagaland: '13', manipur: '14', mizoram: '15', tripura: '16',
  meghalaya: '17', assam: '18', 'west bengal': '19', jharkhand: '20', odisha: '21', chhattisgarh: '22', 'madhya pradesh': '23', gujarat: '24',
  'dadra and nagar haveli and daman and diu': '26', maharashtra: '27', karnataka: '29', goa: '30', lakshadweep: '31', kerala: '32', 'tamil nadu': '33',
  puducherry: '34', 'andaman and nicobar islands': '35', telangana: '36', 'andhra pradesh': '37', ladakh: '38',
}

/** "Karnataka (29)", or the name alone when it is not an Indian state. */
export function stateWithCode(state: string | null | undefined) {
  const name = state?.trim()
  if (!name) return ''
  const code = stateCodes[name.toLowerCase().replace(/&/g, 'and').replace(/\s+/g, ' ')]
  return code ? `${name} (${code})` : name
}

const countries = new Intl.DisplayNames(['en'], { type: 'region' })
function countryName(code: string | null) {
  try {
    return code ? countries.of(code) ?? code : ''
  } catch {
    return code ?? ''
  }
}

/** The address as printed: the street, then city, state and PIN code, and country. */
export function addressLines(a: Address): string[] {
  const place = [a.city, [a.state, a.postalCode].filter(Boolean).join(' ')].filter(Boolean).join(', ')
  return [[a.line1, a.line2].filter(Boolean).join(', '), [place, countryName(a.country)].filter(Boolean).join(', ')].filter(Boolean)
}

export const hasAddress = (a: Address | null | undefined) => !!a && !!(a.line1 || a.line2 || a.city || a.postalCode)
