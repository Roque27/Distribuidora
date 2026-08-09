const apiBaseUrl = (import.meta.env.VITE_API_BASE_URL ?? 'http://localhost:5041')
  .replace(/\/$/, '')

let accessToken = null
let refreshInFlight = null

async function send(path, options = {}) {
  const headers = new Headers(options.headers)
  headers.set('Accept', 'application/json')

  return fetch(`${apiBaseUrl}${path}`, {
    ...options,
    credentials: 'include',
    headers,
    signal: options.signal ?? AbortSignal.timeout(10_000),
  })
}

async function readProblem(response) {
  const problem = await response.json().catch(() => null)
  return problem?.title ?? 'No se pudo completar la operación.'
}

async function readSession(response) {
  const session = await response.json()
  accessToken = session.accessToken
  return session.user
}

export async function login(identifier, password) {
  const response = await send('/api/auth/login', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ identifier, password }),
  })

  if (!response.ok) {
    throw new Error(await readProblem(response))
  }

  return readSession(response)
}

export async function restoreSession() {
  if (!refreshInFlight) {
    refreshInFlight = send('/api/auth/refresh', { method: 'POST' })
      .then(async (response) => {
        if (!response.ok) {
          accessToken = null
          return null
        }

        return readSession(response)
      })
      .finally(() => {
        refreshInFlight = null
      })
  }

  return refreshInFlight
}

export async function authenticatedRequest(path, options = {}) {
  const makeRequest = () => {
    const headers = new Headers(options.headers)
    if (accessToken) {
      headers.set('Authorization', `Bearer ${accessToken}`)
    }

    return send(path, { ...options, headers })
  }

  let response = await makeRequest()
  if (response.status !== 401) {
    return response
  }

  const user = await restoreSession()
  if (!user) {
    return response
  }

  response = await makeRequest()
  return response
}

/**
 * Lee del token si el usuario tiene una credencial temporal sin cambiar.
 *
 * Se decide con el claim y no preguntando al servidor porque el dato ya viajó
 * firmado en el token: una consulta más solo agregaría una espera. Quien decide
 * de verdad sigue siendo el backend, que rechaza todo endpoint no eximido; acá
 * solo se elige qué pantalla mostrar.
 */
export function credencialPendiente() {
  if (!accessToken) {
    return false
  }

  try {
    const [, cuerpo] = accessToken.split('.')
    const normalizado = cuerpo.replace(/-/g, '+').replace(/_/g, '/')
    return Boolean(JSON.parse(atob(normalizado)).pwd_pendiente)
  } catch {
    // Un token que no se puede leer no es motivo para dejar pasar: el servidor
    // va a rechazar igual y el usuario vería errores sin explicación.
    return true
  }
}

export async function logout() {
  try {
    await send('/api/auth/logout', { method: 'POST' })
  } finally {
    accessToken = null
  }
}

export async function logoutAll() {
  try {
    await authenticatedRequest('/api/auth/logout-all', { method: 'POST' })
  } finally {
    accessToken = null
  }
}