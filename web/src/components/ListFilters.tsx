import { useSearchParams } from 'react-router-dom'

/** Keeps list filters in the URL so a filtered list can be bookmarked and survives a reload. */
export function useUrlFilters(onChange?: () => void) {
  const [params, setParams] = useSearchParams()
  const set = (key: string, value: string) => {
    const next = new URLSearchParams(params)
    if (value) next.set(key, value)
    else next.delete(key)
    setParams(next, { replace: true })
    onChange?.()
  }
  return { params, get: (key: string) => params.get(key) ?? '', set }
}
