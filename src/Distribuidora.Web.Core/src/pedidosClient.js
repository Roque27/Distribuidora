import { authenticatedRequest } from './authClient.js'
import { ApiError } from './catalogoClient.js'

const base = '/api/pedidos'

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

function enviarJson(path, method, datos, encabezados) {
  return pedir(path, {
    method,
    headers: { 'Content-Type': 'application/json', ...encabezados },
    body: JSON.stringify(datos),
  })
}

function consulta(parametros) {
  const query = new URLSearchParams()
  for (const [clave, valor] of Object.entries(parametros ?? {})) {
    // Una etapa del ciclo logístico junta varios estados y viaja repitiendo el
    // parámetro. Unirlos con coma daría un solo valor que el servidor buscaría
    // como si fuera el nombre de un estado.
    if (Array.isArray(valor)) {
      valor.forEach((elemento) => query.append(clave, elemento))
      continue
    }

    if (valor !== null && valor !== undefined && valor !== '') {
      query.set(clave, valor)
    }
  }

  const texto = query.toString()
  return texto ? `?${texto}` : ''
}

export const pedidos = {
  buscar: (filtros) => pedir(`${base}${consulta(filtros)}`),

  /**
   * Catálogo cotizable: solo lo que ese comercio puede comprar en esa sucursal,
   * con el precio vigente y una señal booleana de stock. No es el catálogo de
   * productos: ese incluye lo que no tiene precio y lo que la sucursal no
   * comercializa, y ofrecerlo en la toma es prometer algo que después se rechaza.
   *
   * La lista de precios no es un parámetro: sale del cliente.
   */
  catalogo: (filtros) => pedir(`${base}/catalogo${consulta(filtros)}`),

  /**
   * Un borrador viene recotizado con los precios de ahora; un pedido confirmado,
   * tal cual quedó. Por eso el total de un borrador puede cambiar entre que se
   * abre y que se confirma.
   */
  obtener: (id) => pedir(`${base}/${id}`),

  /**
   * Abre el borrador del cliente y la sucursal. Si ya había uno empezado,
   * devuelve ese: no se crean dos carritos para el mismo comercio.
   */
  abrir: (datos) => enviarJson(base, 'POST', datos),

  actualizar: (id, datos) => enviarJson(`${base}/${id}`, 'PUT', datos),

  /** El precio no viaja: lo pone la cotización del servidor. */
  guardarRenglon: (id, datos) => enviarJson(`${base}/${id}/renglones`, 'PUT', datos),

  quitarRenglon: (id, idRenglon) =>
    pedir(`${base}/${id}/renglones/${idRenglon}`, { method: 'DELETE' }),

  /**
   * `totalAceptado` es el total que el usuario tiene en pantalla. El servidor lo
   * compara contra su propio recálculo y responde 409 si cambió; no lo guarda ni
   * lo usa para cobrar.
   *
   * La clave de idempotencia se genera por intento: un reintento por conexión
   * inestable devuelve el pedido ya creado en lugar de numerarlo dos veces.
   */
  confirmar: (id, totalAceptado) =>
    enviarJson(
      `${base}/${id}/confirmacion`,
      'POST',
      { totalAceptado },
      { 'Idempotency-Key': crypto.randomUUID() },
    ),

  cancelar: (id, motivo) => enviarJson(`${base}/${id}/cancelacion`, 'POST', { motivo }),
}

export const ESTADOS_PEDIDO = {
  BORRADOR: 'borrador',
  INGRESADO: 'ingresado',
  APROBADO: 'aprobado',
  AJUSTE_PENDIENTE: 'ajuste pendiente',
  PROPUESTA_VENCIDA: 'propuesta vencida',
  EN_PREPARACION: 'en preparación',
  PREPARADO: 'preparado',
  DESPACHADO: 'despachado',
  CANCELADO: 'cancelado',
  CANCELADO_POR_AJUSTE: 'cancelado por ajuste',
  CANCELADO_SIN_STOCK: 'cancelado sin stock',
}

/**
 * Los tres finales de cancelación. La restricción de la base los trata igual --
 * los tres exigen fecha y usuario -- y la pantalla también: un pedido cancelado
 * no vuelve, sea cual sea el motivo.
 */
export const CANCELADOS = new Set([
  'CANCELADO',
  'CANCELADO_POR_AJUSTE',
  'CANCELADO_SIN_STOCK',
])

/** Estados en los que el pedido todavía no comprometió mercadería. */
export const SIN_RESERVAS = new Set(['BORRADOR', 'INGRESADO'])

export const ETIQUETAS_CANAL = {
  WebCore: 'Web Core',
  WebB2B: 'Web B2B',
  Mobile: 'Mobile',
}

export const ETIQUETAS_ORIGEN_PRECIO = {
  Global: 'importe global',
  Sucursal: 'override de sucursal',
}

export function claseEstado(estado) {
  if (CANCELADOS.has(estado)) {
    return 'etiqueta etiqueta-inactivo'
  }

  if (estado === 'BORRADOR') {
    return 'etiqueta etiqueta-borrador'
  }

  // Esperando una decisión de alguien: el ajuste, la respuesta del cliente o la
  // propuesta que se dejó vencer. Se distingue del pedido que avanza solo.
  if (estado === 'AJUSTE_PENDIENTE' || estado === 'PROPUESTA_VENCIDA') {
    return 'etiqueta etiqueta-borrador'
  }

  return 'etiqueta etiqueta-activo'
}

export function formatearImporte(valor) {
  return Number(valor ?? 0).toLocaleString(undefined, {
    minimumFractionDigits: 2,
    maximumFractionDigits: 2,
  })
}

export function formatearCantidad(valor) {
  return Number(valor ?? 0).toLocaleString(undefined, {
    minimumFractionDigits: 0,
    maximumFractionDigits: 3,
  })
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
