import { authenticatedRequest } from './authClient.js'
import { ApiError } from './catalogoClient.js'

const base = '/api/compras'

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

export const compras = {
  proveedores: {
    listar: (filtros) => pedir(`${base}/proveedores${consulta(filtros)}`),
    obtener: (id) => pedir(`${base}/proveedores/${id}`),
    crear: (datos) => enviarJson(`${base}/proveedores`, 'POST', datos),
    actualizar: (id, datos) => enviarJson(`${base}/proveedores/${id}`, 'PUT', datos),
    activar: (id) => pedir(`${base}/proveedores/${id}/activacion`, { method: 'POST' }),
    inactivar: (id) => pedir(`${base}/proveedores/${id}/activacion`, { method: 'DELETE' }),
    codigos: (id) => pedir(`${base}/proveedores/${id}/codigos`),
    asociarCodigo: (id, datos) => enviarJson(`${base}/proveedores/${id}/codigos`, 'PUT', datos),
  },

  ordenes: {
    buscar: (filtros) => pedir(`${base}/ordenes${consulta(filtros)}`),
    obtener: (id) => pedir(`${base}/ordenes/${id}`),
    recepciones: (id) => pedir(`${base}/ordenes/${id}/recepciones`),
    crear: (datos) => enviarJson(`${base}/ordenes`, 'POST', datos),
    actualizar: (id, datos) => enviarJson(`${base}/ordenes/${id}`, 'PUT', datos),
    emitir: (id) => pedir(`${base}/ordenes/${id}/emision`, { method: 'POST' }),
    cancelar: (id) => pedir(`${base}/ordenes/${id}/cancelacion`, { method: 'POST' }),
  },

  recepciones: {
    obtener: (id) => pedir(`${base}/recepciones/${id}`),

    /**
     * La confirmación viaja con una clave de idempotencia generada por el
     * cliente (decisión D005): un reintento por conexión inestable devuelve la
     * respuesta original en lugar de duplicar los ingresos de inventario.
     */
    confirmar: (datos) =>
      pedir(`${base}/recepciones`, {
        method: 'POST',
        headers: {
          'Content-Type': 'application/json',
          'Idempotency-Key': crypto.randomUUID(),
        },
        body: JSON.stringify(datos),
      }),
  },
}

export const ESTADOS_ORDEN = {
  BORRADOR: 'Borrador',
  EMITIDA: 'Emitida',
  RECIBIDA_PARCIAL: 'Recibida parcial',
  RECIBIDA: 'Recibida',
  CANCELADA: 'Cancelada',
}

export function formatearImporte(valor) {
  return Number(valor ?? 0).toLocaleString(undefined, {
    minimumFractionDigits: 2,
    maximumFractionDigits: 2,
  })
}
