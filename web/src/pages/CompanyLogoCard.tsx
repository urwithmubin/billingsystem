import { useRef, type ChangeEvent } from 'react'
import { api } from '../lib/api'
import { companyLogoKey, useCompanyLogo } from '../lib/companyLogo'
import { useSave } from '../lib/useSave'
import { Alert, Button, Card } from '../components/ui'

const maxBytes = 2 * 1024 * 1024

/** The logo printed at the top of the company's documents: upload, replace or remove. */
export function CompanyLogoCard({ companyId, companyName, canEdit }: { companyId: string; companyName: string; canEdit: boolean }) {
  const input = useRef<HTMLInputElement>(null)
  const logo = useCompanyLogo(companyId)
  const refresh = [companyLogoKey(companyId), ['companies', 'letterheads']]
  const save = useSave((file: File | null) => {
    const body = new FormData()
    if (file) body.set('file', file)
    return api(`/companies/${companyId}/logo`, file ? { method: 'PUT', body } : { method: 'DELETE' })
  }, refresh)

  function choose(e: ChangeEvent<HTMLInputElement>) {
    const file = e.target.files?.[0]
    e.target.value = ''
    if (!file) return
    if (file.size > maxBytes) save.setProblem({ title: 'The logo must be 2 MB or smaller.' })
    else save.mutate(file)
  }

  const problem = save.problem && (Object.values(save.problem.errors ?? {}).flat().join(' ') || save.problem.title || 'Something went wrong.')

  return (
    <Card title="Logo">
      <div className="space-y-4">
        {problem && <Alert>{problem}</Alert>}
        {logo.isError && <Alert>The logo could not be loaded.</Alert>}
        <div className="flex flex-wrap items-center gap-x-6 gap-y-4">
          <div className="grid h-24 w-56 shrink-0 place-items-center rounded-control border border-rule bg-surface p-3">
            {logo.isLoading ? <span className="skeleton h-10 w-32" />
              : logo.data ? <img src={logo.data} alt={`${companyName} logo`} className="max-h-full max-w-full object-contain" />
              : <span className="text-sm text-muted">{logo.isError ? 'Not available' : 'No logo yet'}</span>}
          </div>
          <div className="min-w-0 space-y-3">
            <p className="max-w-[60ch] text-sm text-muted">Printed at the top of invoices and reports. PNG or JPG, up to 2 MB.</p>
            {canEdit && (
              <div className="flex flex-wrap gap-2">
                <input ref={input} type="file" className="hidden" aria-label="Logo file" accept=".png,.jpg,.jpeg" onChange={choose} />
                <Button type="button" variant="secondary" icon="upload" disabled={save.isPending} onClick={() => input.current?.click()}>
                  {save.isPending ? 'Saving…' : logo.data ? 'Replace logo' : 'Upload logo'}
                </Button>
                {logo.data && <Button type="button" variant="ghost" icon="trash" disabled={save.isPending} onClick={() => save.mutate(null)}>Remove</Button>}
              </div>
            )}
          </div>
        </div>
      </div>
    </Card>
  )
}
