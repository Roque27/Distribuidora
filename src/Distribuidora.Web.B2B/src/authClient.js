export const apiBaseUrl = (import.meta.env.VITE_API_BASE_URL ?? 'http://localhost:5041')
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