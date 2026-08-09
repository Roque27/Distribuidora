import { authenticatedRequest } from './authClient.js'
import { ApiError } from './catalogoClient.js'

const base = '/api/accesos'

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

export const accesos = {
  solicitudes: (estado) => pedir(`${base}/solicitudes${consulta({ estado })}`),

  /**
   * Aprobar crea el vínculo contra el cliente elegido y activa la cuenta. Lo que
   * el solicitante declaró es texto: nadie lo resolvió por él, así que quien
   * revisa es el que decide contra qué comercio vincularlo.
   */
  aprobar: (idSolicitud, idCliente, motivo) =>
    enviarJson(`${base}/solicitudes/${idSolicitud}/aprobacion`, 'POST', { idCliente, motivo }),

  rechazar: (idSolicitud, motivo) =>
    enviarJson(`${base}/solicitudes/${idSolicitud}/rechazo`, 'POST', { motivo }),

  vinculos: (idCliente) => pedir(`${base}/vinculos${consulta({ idCliente })}`),

  /**
   * Suspender o revocar corta el acceso comercial y cierra las sesiones de esa
   * cuenta. La cuenta de usuario no se borra.
   */
  cambiarEstado: (idClienteUsuario, estado, motivo) =>
    enviarJson(`${base}/vinculos/${idClienteUsuario}/estado`, 'POST', { estado, motivo }),
}

export const ETIQUETAS_SOLICITUD = {
  Pendiente: 'pendiente',
  Aprobada: 'aprobada',
  Rechazada: 'rechazada',
}

export const ETIQUETAS_VINCULO = {
  Aprobada: 'aprobada',
  Suspendida: 'suspendida',
  Revocada: 'revocada',
}

export function claseEstado(estado) {
  if (estado === 'Aprobada') {
    return 'etiqueta etiqueta-activo'
  }

  return estado === 'Pendiente' ? 'etiqueta etiqueta-borrador' : 'etiqueta etiqueta-inactivo'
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
