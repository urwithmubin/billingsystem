import { useQuery } from '@tanstack/react-query'
import { useParams } from 'react-router-dom'
import { api } from './api'

/** The document named in the address, from the same cache as its own page. */
export function usePrintDocument<T>(path: string) {
  const { id } = useParams()
  return useQuery({ queryKey: [path, id], queryFn: () => api<T>(`${path}/${id}`) })
}
