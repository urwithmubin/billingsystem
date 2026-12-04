import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { api, ApiError } from '../lib/api'
import { download } from '../pages/reports/download'
import { Alert, Button, Modal } from './ui'

type ImportColumn = { name: string; required: boolean; hint?: string | null; example?: string | null }
type ImportError = { line: number; field: string; message: string }
type ImportResult = { rows: number; created: number; skipped: number; skippedCodes: string[]; errors: ImportError[]; applied: boolean; note?: string | null }

/**
 * Bulk import from a spreadsheet: download the template, upload a file to check it (nothing is saved), then import.
 * Rows whose code already exists are skipped, so the same file can be uploaded again safely.
 */
export function ImportDialog({ path, title, endpoint, help, onClose }: {
  path: string
  title: string
  /** Import URL when it is not {path}/import, e.g. /stock-documents/opening-import. */
  endpoint?: string
  /** Replaces the default step 2 ("one row per record…"). */
  help?: string
  onClose: () => void
}) {
  const queryClient = useQueryClient()
  const [file, setFile] = useState<File | null>(null)
  const base = endpoint ?? `${path}/import`
  const name = (endpoint ?? path).replace(/^\//, '').replaceAll('/', '-')
  const columns = useQuery({ queryKey: [base, 'import-columns'], queryFn: () => api<ImportColumn[]>(`${base}/columns`), staleTime: Infinity })

  const run = useMutation<ImportResult, ApiError, boolean>({
    mutationFn: (apply) => {
      const form = new FormData()
      form.append('file', file!)
      return api<ImportResult>(`${base}?dryRun=${!apply}`, { method: 'POST', body: form })
    },
    onSuccess: (result) => {
      if (result.applied) {
        void queryClient.invalidateQueries({ queryKey: [path] })
        void queryClient.invalidateQueries({ queryKey: ['options'] })
      }
    },
  })
  const result = run.data
  const ready = result && !result.applied && result.errors.length === 0 && result.created > 0

  function choose(f: File | null) {
    setFile(f)
    run.reset()
    if (f) run.mutate(false)
  }

  return (
    <Modal title={`Import ${title.toLowerCase()}`} open onClose={onClose}>
      <div className="space-y-4 text-sm">
        <ol className="list-decimal space-y-1 pl-5 text-slate-600">
          <li>
            Download the template:{' '}
            <button type="button" className="font-medium text-brand-700 hover:underline" onClick={() => void download(`${base}/template`, `${name}-import.xlsx`)}>Excel</button>
            {' · '}
            <button type="button" className="font-medium text-brand-700 hover:underline" onClick={() => void download(`${base}/template?format=csv`, `${name}-import.csv`)}>CSV</button>
          </li>
          <li>{help ?? 'Fill one row per record. Refer to other masters by their code. Codes that already exist are skipped, never changed.'}</li>
          <li>Upload the file. It is checked first and nothing is saved until you press Import.</li>
        </ol>

        {columns.data && (
          <details className="rounded-md border border-slate-200 px-3 py-2">
            <summary className="cursor-pointer font-medium text-slate-700">Columns ({columns.data.length})</summary>
            <ul className="mt-2 grid gap-x-4 gap-y-1 sm:grid-cols-2">
              {columns.data.map((c) => (
                <li key={c.name}>
                  <span className="font-medium text-slate-800">{c.name}</span>
                  {c.required && <span className="text-red-600"> *</span>}
                  {c.hint && <span className="text-slate-500"> · {c.hint}</span>}
                </li>
              ))}
            </ul>
          </details>
        )}

        <label className="flex flex-col gap-1.5">
          <span className="font-medium text-slate-700">File (.xlsx or .csv, up to 5,000 rows)</span>
          <input type="file" accept=".xlsx,.csv" onChange={(e) => choose(e.target.files?.[0] ?? null)} className="text-sm" />
        </label>

        {run.isPending && <p className="text-slate-500">Checking…</p>}
        {run.error && <Alert>{run.error.problem.title ?? run.error.message}</Alert>}

        {result && (
          <div className="space-y-3">
            {result.applied ? (
              <div className="rounded-md border border-emerald-200 bg-emerald-50 px-3 py-2 text-emerald-800">
                {result.note ?? <>Imported {result.created} {result.created === 1 ? 'record' : 'records'}.</>}{result.skipped > 0 && ` Skipped ${result.skipped} that already existed.`}
              </div>
            ) : result.errors.length > 0 ? (
              <Alert>
                {result.errors.length} {result.errors.length === 1 ? 'problem' : 'problems'} in {result.rows} rows. Fix them and upload the file again. Nothing was saved.
              </Alert>
            ) : (
              <div className="rounded-md border border-slate-200 bg-slate-50 px-3 py-2 text-slate-700">
                {result.created > 0 ? `${result.created} ${result.created === 1 ? 'row' : 'rows'} ready to import.` : 'Nothing new to import.'}{result.note && ` ${result.note}`}
                {result.skipped > 0 && ` ${result.skipped} already exist and will be skipped (${result.skippedCodes.slice(0, 5).join(', ')}${result.skipped > 5 ? '…' : ''}).`}
              </div>
            )}

            {result.errors.length > 0 && (
              <div className="max-h-64 overflow-y-auto rounded-md border border-slate-200">
                <table className="w-full text-left text-sm">
                  <thead className="sticky top-0 bg-slate-50 text-xs uppercase text-slate-500">
                    <tr><th className="px-3 py-2">Row</th><th className="px-3 py-2">Column</th><th className="px-3 py-2">Problem</th></tr>
                  </thead>
                  <tbody className="divide-y divide-slate-100">
                    {result.errors.map((e, i) => (
                      <tr key={i}><td className="px-3 py-1.5 tabular-nums">{e.line}</td><td className="px-3 py-1.5">{e.field}</td><td className="px-3 py-1.5">{e.message}</td></tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </div>
        )}

        <div className="flex justify-end gap-2">
          <Button variant="secondary" onClick={onClose}>{result?.applied ? 'Close' : 'Cancel'}</Button>
          {!result?.applied && <Button disabled={!ready || run.isPending} onClick={() => run.mutate(true)}>Import{ready ? ` ${result.created}` : ''}</Button>}
        </div>
      </div>
    </Modal>
  )
}
