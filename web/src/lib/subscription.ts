import { useQuery } from '@tanstack/react-query'
import { api } from './api'
import { useAuth } from './auth'

export type Usage = { key: string; label: string; used: number; limit: number | null; unit: string }
export type Subscription = {
  planId: string | null; planCode: string | null; planName: string | null; state: number; endsOn: string | null; graceEndsOn: string | null
  features: { code: string; name: string; included: boolean }[]; usage: Usage[]
}

/** Matches SubscriptionState on the server. */
export const subscriptionStates: Record<number, { label: string; tone: string }> = {
  0: { label: 'No plan limits', tone: 'bg-slate-100 text-slate-600 ring-slate-200' },
  1: { label: 'Trial', tone: 'bg-sky-50 text-sky-700 ring-sky-200' },
  2: { label: 'Active', tone: 'bg-green-50 text-green-700 ring-green-200' },
  3: { label: 'Grace period', tone: 'bg-amber-50 text-amber-800 ring-amber-200' },
  4: { label: 'Read-only', tone: 'bg-red-50 text-red-700 ring-red-200' },
}

export const planFeatures = [
  { code: 'store', name: 'Store' },
  { code: 'sales', name: 'Sales' },
  { code: 'expenses', name: 'Expenses' },
  { code: 'people', name: 'People' },
  { code: 'reports', name: 'Reports' },
]

/** The tenant's plan. Platform admins have no tenant, so nothing is fetched for them. */
export function useSubscription() {
  const { user } = useAuth()
  const query = useQuery({
    queryKey: ['subscription', user?.tenantId],
    queryFn: () => api<Subscription>('/subscription'),
    enabled: !!user && !user.isPlatformAdmin,
    staleTime: 60_000,
  })
  const includes = (feature?: string) => !feature || !query.data || query.data.features.some((f) => f.code === feature && f.included)
  return { ...query, includes }
}

export type PlanOption = {
  id: string; code: string; name: string; description: string | null; features: string[]; maxUsers: number | null; maxCompanies: number | null
  maxProjects: number | null; maxStorageMb: number | null; maxInvoicesPerMonth: number | null; defaultDays: number | null; current: boolean
}

export type UpgradeRequest = {
  id: string; tenantId: string; tenantCode: string; tenantName: string; planId: string; planName: string; fromPlanName: string | null
  requestedByName: string; requestedByEmail: string; note: string | null; status: number; createdAt: string; decidedAt: string | null
  decidedByName: string | null; decisionNote: string | null
}

/** Matches UpgradeRequestStatus on the server. */
export const upgradeStatuses: Record<number, { label: string; tone: string }> = {
  1: { label: 'Waiting', tone: 'bg-amber-50 text-amber-800 ring-amber-200' },
  2: { label: 'Approved', tone: 'bg-green-50 text-green-700 ring-green-200' },
  3: { label: 'Declined', tone: 'bg-red-50 text-red-700 ring-red-200' },
  4: { label: 'Cancelled', tone: 'bg-slate-100 text-slate-600 ring-slate-200' },
}
