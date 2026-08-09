import { authenticatedRequest, apiBaseUrl } from './authClient.js'

/**
 * El comercio para el que opera la cuenta **no viaja como parámetro**: el
 * backend lo resuelve desde el vínculo aprobado de la sesión. Acá no hay ningún
 * identificador de cliente que el navegador pueda cambiar.
 */
async function pedir(path, options = {}) {
  const response = await authenticatedRequest(path, options)

  if (response.status === 204) {
    return null
  }

  const cuerpo = await response.json().catch(() => null)

  if (!response.ok) {
    const error = new Error(cuerpo?.title ?? 'No se pudo completar la operación.')
    error.tipo = cuerpo?.type ?? null
    error.estado = response.status
    throw error
  }

  return cuerpo
}

export function contexto() {
  return pedir('/api/portal/contexto')
}

export function cartera() {
  return pedir('/api/portal/cartera')
}

/**
 * Autorregistro. Es anónimo, así que no pasa por `authenticatedRequest`: no hay
 * token que mandar todavía.
 *
 * La respuesta es siempre la misma exista o no el comercio declarado en el
 * padrón: quien revisa es el que busca y vincula.
 */
export async function registrar(datos) {
  const response = await fetch(`${apiBaseUrl}/api/accesos/solicitudes`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json' },
    body: JSON.stringify(datos),
  })

  if (response.status === 204) {
    return
  }

  const cuerpo = await response.json().catch(() => null)
  throw new Error(cuerpo?.title ?? 'No se pudo registrar la solicitud.')
}
