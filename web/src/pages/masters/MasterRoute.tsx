import { Navigate, useParams } from 'react-router-dom'
import { MasterPage } from './MasterPage'
import { masterConfigs } from './configs'

export function MasterRoute() {
  const { key = '' } = useParams()
  const config = masterConfigs[key]
  return config ? <MasterPage key={key} config={config} /> : <Navigate to="/" replace />
}
