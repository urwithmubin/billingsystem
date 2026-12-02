import { apiBlob } from '../../lib/api'

/** Fetches a CSV export with the user's token and saves it. */
export async function download(path: string, fileName: string) {
  const blob = await apiBlob(path)
  const url = URL.createObjectURL(blob)
  const a = document.createElement('a')
  a.href = url
  a.download = fileName
  a.click()
  URL.revokeObjectURL(url)
}
