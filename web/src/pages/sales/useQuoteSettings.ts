import { useQuery } from '@tanstack/react-query'
import { api } from '../../lib/api'
import type { QuoteSettings } from './salesTypes'

/** Default validity and terms, and the tenant's own fields. */
export const useQuoteSettings = () => useQuery({ queryKey: ['/quotes', 'settings'], queryFn: () => api<QuoteSettings>('/quotes/settings') })
