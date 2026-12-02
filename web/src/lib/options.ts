import { useQuery } from '@tanstack/react-query'
import { api } from './api'
import type { Paged } from './types'

/* eslint-disable @typescript-eslint/no-explicit-any */
export type Option = { id: string; code: string; name?: string; legalName?: string; [key: string]: any }

/** Active records of a master for pickers (first 200), cached briefly and shared across screens. */
export const useList = (path: string, enabled = true) =>
  useQuery({ queryKey: ['options', path], queryFn: () => api<Paged<Option>>(`${path}?pageSize=200&status=active`), staleTime: 30_000, enabled }).data?.items ?? []
