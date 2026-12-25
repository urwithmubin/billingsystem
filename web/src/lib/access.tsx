import { useQuery } from '@tanstack/react-query'
import { api } from './api'
import { useAuth } from './auth'

type MyAccess = { isTenantAdmin: boolean; permissions: string[] }

/** The signed-in user's permission codes. The UI hides what the user cannot do; the API still checks every call. */
export function useAccess() {
  const { user } = useAuth()
  const query = useQuery({
    queryKey: ['my-permissions', user?.id],
    queryFn: () => api<MyAccess>('/auth/me/permissions'),
    enabled: !!user,
    staleTime: 60_000,
  })
  const can = (...codes: string[]) => !!query.data && (query.data.isTenantAdmin || codes.some((c) => query.data!.permissions.includes(c)))
  return { can, isAdmin: query.data?.isTenantAdmin === true, ready: query.isSuccess }
}
