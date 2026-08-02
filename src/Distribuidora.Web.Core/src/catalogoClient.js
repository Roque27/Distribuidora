import { authenticatedRequest } from './authClient.js'

/**
 * Error de negocio devuelto por la API. El backend usa ProblemDetails y pone el
 * código de error del catálogo en `type`, así que la pantalla puede distinguir
 * un duplicado de una configuración incompleta sin leer el mensaje.
 */
export class ApiError extends Error {
  constructor(mensaje, codigo, estado) {
    super(mensaje)
    this.name = 'ApiError'
    this.codigo = codigo
    this.estado = estado
  }
}

async function pedir(path, options = {}) {
  const response = await authenticatedRequest(path, options)

  if (response.status === 204) {
    return null
  }

  const cuerpo = await response.json().catch(() => null)

  if (!response.ok) {
    throw new ApiError(
      cuerpo?.title ?? 'No se pudo completar la operación.',
      cuerpo?.type ?? null,
      response.status,
    )
  }

  return cuerpo
}

function enviarJson(path, metodo, cuerpo) {
  return pedir(path, {
    method: metodo,
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(cuerpo),
  })
}

function consulta(parametros) {
  const query = new URLSearchParams()
  for (const [clave, valor] of Object.entries(parametros)) {
    if (valor !== null && valor !== undefined && valor !== '') {
      query.set(clave, valor)
    }
  }

  const texto = query.toString()
  return texto ? `?${texto}` : ''
}

const base = '/api/catalogo'

export const catalogo = {
  tiposMedicion: () => pedir(`${base}/tipos-medicion`),
  unidades: () => pedir(`${base}/unidades`),

  categorias: {
    listar: (soloActivas = false) => pedir(`${base}/categorias${consulta({ soloActivas })}`),
    crear: (datos) => enviarJson(`${base}/categorias`, 'POST', datos),
    actualizar: (id, datos) => enviarJson(`${base}/categorias/${id}`, 'PUT', datos),
    activar: (id) => pedir(`${base}/categorias/${id}/activar`, { method: 'POST' }),
    inactivar: (id) => pedir(`${base}/categorias/${id}/inactivar`, { method: 'POST' }),
  },

  marcas: {
    listar: (soloActivas = false) => pedir(`${base}/marcas${consulta({ soloActivas })}`),
    crear: (datos) => enviarJson(`${base}/marcas`, 'POST', datos),
    actualizar: (id, datos) => enviarJson(`${base}/marcas/${id}`, 'PUT', datos),
    activar: (id) => pedir(`${base}/marcas/${id}/activar`, { method: 'POST' }),
    inactivar: (id) => pedir(`${base}/marcas/${id}/inactivar`, { method: 'POST' }),
  },

  productos: {
    buscar: (filtros) => pedir(`${base}/productos${consulta(filtros)}`),
    obtener: (id) => pedir(`${base}/productos/${id}`),
    crear: (datos) => enviarJson(`${base}/productos`, 'POST', datos),
    actualizar: (id, datos) => enviarJson(`${base}/productos/${id}`, 'PUT', datos),
    activar: (id) => pedir(`${base}/productos/${id}/activar`, { method: 'POST' }),
    inactivar: (id) => pedir(`${base}/productos/${id}/inactivar`, { method: 'POST' }),
    presentaciones: (id) => pedir(`${base}/productos/${id}/presentaciones`),
    crearPresentacion: (id, datos) => enviarJson(`${base}/productos/${id}/presentaciones`, 'POST', datos),
  },

  presentaciones: {
    actualizar: (id, datos) => enviarJson(`${base}/presentaciones/${id}`, 'PUT', datos),
    activar: (id) => pedir(`${base}/presentaciones/${id}/activar`, { method: 'POST' }),
    inactivar: (id) => pedir(`${base}/presentaciones/${id}/inactivar`, { method: 'POST' }),
    definirComposicion: (id, datos) => enviarJson(`${base}/presentaciones/${id}/composicion`, 'PUT', datos),
    codigosBarras: (id) => pedir(`${base}/presentaciones/${id}/codigos-barras`),
    agregarCodigo: (id, datos) => enviarJson(`${base}/presentaciones/${id}/codigos-barras`, 'POST', datos),
    inactivarCodigo: (idCodigo) => pedir(`${base}/presentaciones/codigos-barras/${idCodigo}`, { method: 'DELETE' }),
  },
}

/**
 * Réplica de la conversión del backend para la vista previa. No sustituye la
 * validación del servidor: solo evita que el operador confirme algo que va a
 * ser rechazado.
 */
export function calcularFactor(cantidadContenida, unidadContenida, unidadBase) {
  if (!unidadContenida || !unidadBase) {
    return null
  }

  if (unidadContenida.idTipoMedicion !== unidadBase.idTipoMedicion) {
    return null
  }

  const cantidad = Number(cantidadContenida)
  if (!Number.isFinite(cantidad) || cantidad <= 0) {
    return null
  }

  return (cantidad * Number(unidadContenida.factor)) / Number(unidadBase.factor)
}
