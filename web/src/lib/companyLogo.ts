import { useQuery } from '@tanstack/react-query'
import { apiBlob } from './api'

export const companyLogoKey = (companyId: string | undefined) => ['company-logo', companyId]

const dataUrl = (blob: Blob) => new Promise<string>((resolve, reject) => {
  const reader = new FileReader()
  reader.onload = () => resolve(reader.result as string)
  reader.onerror = () => reject(reader.error)
  reader.readAsDataURL(blob)
})

/** The company's logo as a data URL, or null when it has none. */
export const useCompanyLogo = (companyId: string | undefined) =>
  useQuery({
    queryKey: companyLogoKey(companyId),
    queryFn: async () => {
      const blob = await apiBlob(`/companies/${companyId}/logo`)
      return blob.size ? dataUrl(blob) : null
    },
    enabled: !!companyId,
    staleTime: 5 * 60_000,
  })
