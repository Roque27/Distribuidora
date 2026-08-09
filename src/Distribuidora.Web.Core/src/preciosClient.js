import { authenticatedRequest } from './authClient.js'
import { ApiError } from './catalogoClient.js'

const base = '/api/precios'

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

export const precios = {
  listas: {
    listar: (soloActivas = false) => pedir(`${base}/listas${consulta({ soloActivas })}`),
    obtener: (id) => pedir(`${base}/listas/${id}`),
    crear: (datos) => enviarJson(`${base}/listas`, 'POST', datos),
    actualizar: (id, datos) => enviarJson(`${base}/listas/${id}`, 'PUT', datos),
    activar: (id) => pedir(`${base}/listas/${id}/activacion`, { method: 'POST' }),
    inactivar: (id) => pedir(`${base}/listas/${id}/activacion`, { method: 'DELETE' }),
    marcarPredeterminada: (id) => pedir(`${base}/listas/${id}/predeterminada`, { method: 'POST' }),
  },

  importes: {
    buscar: (idLista, filtros) => pedir(`${base}/listas/${idLista}/precios${consulta(filtros)}`),

    historial: (idLista, idProducto, idPresentacion) =>
      pedir(`${base}/listas/${idLista}/precios/historial${consulta({ idProducto, idPresentacion })}`),

    registrar: (idLista, datos) => enviarJson(`${base}/listas/${idLista}/precios`, 'POST', datos),

    /**
     * Terminar la vigencia no borra el precio: queda con su tramo cerrado para
     * que los documentos anteriores puedan mostrar con qué importe se cerraron.
     */
    cerrar: (idPrecio, hasta) =>
      enviarJson(`${base}/listas/precios/${idPrecio}/cierre`, 'POST', { hasta }),

    faltantes: (idLista, referencia) =>
      pedir(`${base}/listas/${idLista}/faltantes${consulta({ referencia })}`),
  },

  masivas: {
    vistaPrevia: (idLista, datos) =>
      enviarJson(`${base}/listas/${idLista}/actualizaciones/vista-previa`, 'POST', datos),
    aplicar: (idLista, datos) => enviarJson(`${base}/listas/${idLista}/actualizaciones`, 'POST', datos),
    listar: (idLista) => pedir(`${base}/listas/${idLista}/actualizaciones`),
  },

  sucursal: {
    precios: (idSucursal, idLista) =>
      pedir(`${base}/sucursales/${idSucursal}/precios${consulta({ idLista })}`),

    registrarPrecio: (idSucursal, datos) =>
      enviarJson(`${base}/sucursales/${idSucursal}/precios`, 'POST', datos),

    cerrarPrecio: (idSucursal, idPrecioSucursal, hasta) =>
      enviarJson(`${base}/sucursales/${idSucursal}/precios/${idPrecioSucursal}/cierre`, 'POST', { hasta }),

    exclusiones: (idSucursal) => pedir(`${base}/sucursales/${idSucursal}/exclusiones`),

    excluir: (idSucursal, datos) =>
      enviarJson(`${base}/sucursales/${idSucursal}/exclusiones`, 'PUT', datos),

    incluir: (idSucursal, idProducto, idPresentacion) =>
      pedir(`${base}/sucursales/${idSucursal}/exclusiones${consulta({ idProducto, idPresentacion })}`, {
        method: 'DELETE',
      }),
  },

  cotizaciones: {
    resolver: (filtros) => pedir(`${base}/cotizaciones${consulta(filtros)}`),
    subtotal: (filtros) => pedir(`${base}/cotizaciones/subtotal${consulta(filtros)}`),
  },
}

export const ETIQUETAS_VIGENCIA = {
  Vigente: 'vigente',
  Futura: 'futura',
  Vencida: 'vencida',
}

export const ETIQUETAS_ORIGEN = {
  Global: 'importe global',
  Sucursal: 'override de sucursal',
}

/**
 * Estado de una vigencia frente a un instante. Es la misma regla que aplica el
 * backend: el rango es semiabierto, así que el instante en que termina un precio
 * ya pertenece al siguiente.
 */
export function estadoVigencia(vigencia, referencia = new Date()) {
  const desde = new Date(vigencia.desde)
  if (referencia < desde) {
    return 'Futura'
  }

  if (!vigencia.hasta) {
    return 'Vigente'
  }

  return referencia < new Date(vigencia.hasta) ? 'Vigente' : 'Vencida'
}

export function claseVigencia(estado) {
  if (estado === 'Vigente') {
    return 'etiqueta etiqueta-activo'
  }

  return estado === 'Futura' ? 'etiqueta etiqueta-borrador' : 'etiqueta etiqueta-inactivo'
}

export function formatearImporte(valor) {
  return Number(valor ?? 0).toLocaleString(undefined, {
    minimumFractionDigits: 2,
    maximumFractionDigits: 2,
  })
}

export function formatearFecha(valor) {
  if (!valor) {
    return 'sin fin'
  }

  return new Date(valor).toLocaleString(undefined, {
    year: 'numeric',
    month: '2-digit',
    day: '2-digit',
    hour: '2-digit',
    minute: '2-digit',
  })
}

/**
 * Convierte lo que escribe un `datetime-local` a un instante con zona. El input
 * entrega hora local sin offset y el backend trabaja en `timestamptz`: mandarlo
 * crudo lo interpretaría como UTC y correría el arranque de la vigencia.
 */
export function aInstante(valorLocal) {
  return valorLocal ? new Date(valorLocal).toISOString() : null
}

export function aValorLocal(instante) {
  const fecha = instante ? new Date(instante) : new Date()
  const desfase = fecha.getTimezoneOffset() * 60000
  return new Date(fecha.getTime() - desfase).toISOString().slice(0, 16)
}
