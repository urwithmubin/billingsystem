import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { ApiError, type Problem } from './api'

/** Wraps a save call: keeps the RFC 7807 problem for field errors and refreshes the given queries. */
export function useSave<TArgs, TResult>(fn: (args: TArgs) => Promise<TResult>, invalidate: unknown[][], onSuccess?: (result: TResult) => void) {
  const queryClient = useQueryClient()
  const [problem, setProblem] = useState<Problem | null>(null)
  const mutation = useMutation({
    mutationFn: fn,
    onMutate: () => setProblem(null),
    onSuccess: (result) => {
      invalidate.forEach((queryKey) => queryClient.invalidateQueries({ queryKey }))
      onSuccess?.(result)
    },
    onError: (err) => setProblem(err instanceof ApiError ? err.problem : { title: 'Something went wrong.' }),
  })
  return { ...mutation, problem, setProblem }
}
