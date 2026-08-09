import { authenticatedRequest } from './authClient.js'
import { ApiError } from './catalogoClient.js'

const base = '/api/usuarios'

/**
 * Tipo con el que el backend marca que el usuario tiene una credencial temporal
 * sin cambiar. Mientras eso pase, todo endpoint que no sea el cambio de password
 * o el cierre de sesión responde 403 con este tipo.
 */
export const CREDENCIAL_PENDIENTE = 'credencial_pendiente'

async function pedir(path, options = {}) {
  const response = await authenticatedRequest(path, options)

  if (response.status === 204) {
    return null
  }

  const cuerpo = await response.json().catch(() => null)

  if (!response.ok) {
    throw new ApiError(
      cuerpo?.title ?? cuerpo?.mensaje ?? 'No se pudo completar la operación.',
      cuerpo?.type ?? cuerpo?.error ?? null,
      response.status,
    )
  }

  return cuerpo
}

function enviarJson(path, method, datos) {
  return pedir(path, {
    method,
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(datos),
  })
}

function consulta(parametros) {
  const query = new URLSearchParams()
  for (const [clave, valor] of Object.entries(parametros ?? {})) {
    if (valor !== null && valor !== undefined && valor !== '') {
      query.set(clave, valor)
    }
  }

  const texto = query.toString()
  return texto ? `?${texto}` : ''
}

export const usuarios = {
  buscar: (filtros) => pedir(`${base}${consulta(filtros)}`),
  obtener: (id) => pedir(`${base}/${id}`),
  roles: () => pedir(`${base}/roles`),
  eventos: (id) => pedir(`${base}/${id}/eventos`),
  crear: (datos) => enviarJson(base, 'POST', datos),
  actualizar: (id, datos) => enviarJson(`${base}/${id}`, 'PUT', datos),
  cambiarRol: (id, codigoRol) => enviarJson(`${base}/${id}/rol`, 'POST', { codigoRol }),
  reactivar: (id) => pedir(`${base}/${id}/activacion`, { method: 'POST' }),
  inactivar: (id) => pedir(`${base}/${id}/activacion`, { method: 'DELETE' }),

  /**
   * Devuelve el password temporal en claro. **Es la única vez que existe**: no
   * se persiste, no se puede volver a consultar y nadie lo recupera. La pantalla
   * tiene que decirlo antes de que el usuario cierre el aviso.
   */
  generarCredencial: (id) => pedir(`${base}/${id}/credencial`, { method: 'POST' }),

  alcance: (idUsuario) => pedir(`/api/organizacion/alcance${consulta({ idUsuario })}`),

  asignarSucursal: (datos) => enviarJson('/api/organizacion/alcance', 'POST', datos),

  quitarSucursal: (idUsuario, idSucursal) =>
    pedir(`/api/organizacion/alcance${consulta({ idUsuario, idSucursal })}`, { method: 'DELETE' }),
}

export const password = {
  cambiar: (passwordActual, passwordNuevo) =>
    enviarJson('/api/auth/password', 'POST', { passwordActual, passwordNuevo }),
}

export const ETIQUETAS_EVENTO = {
  ALTA: 'alta',
  MODIFICACION: 'modificación',
  CAMBIO_ROL: 'cambio de rol',
  INACTIVACION: 'inactivación',
  REACTIVACION: 'reactivación',
  CREDENCIAL_INICIAL: 'credencial inicial',
  RESETEO: 'reseteo de password',
  CAMBIO_PROPIO: 'cambió su password',
}

/**
 * La misma política que aplica el backend. Se repite acá solo para avisar antes
 * de enviar: quien decide es el servidor, y si los dos difieren gana el mensaje
 * del servidor.
 */
export const POLITICA_PASSWORD = 'Ocho caracteres como mínimo, con mayúscula, minúscula y dígito.'

export function cumplePolitica(valor) {
  return (
    typeof valor === 'string' &&
    valor.length >= 8 &&
    /[a-z]/.test(valor) &&
    /[A-Z]/.test(valor) &&
    /[0-9]/.test(valor)
  )
}

export function formatearFecha(valor) {
  if (!valor) {
    return '—'
  }

  return new Date(valor).toLocaleString(undefined, {
    year: 'numeric',
    month: '2-digit',
    day: '2-digit',
    hour: '2-digit',
    minute: '2-digit',
  })
}
