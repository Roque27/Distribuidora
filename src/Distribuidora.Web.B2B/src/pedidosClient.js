import { authenticatedRequest } from './authClient.js'

/**
 * Catálogo, carrito e historial del comercio.
 *
 * Igual que en `portalClient`, **el comercio no viaja en ninguna llamada**: sale
 * del vínculo aprobado de la sesión. Lo único que se elige acá es la sucursal
 * donde se compra, y el backend comprueba que sea una de las habilitadas.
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

function conCuerpo(metodo, cuerpo, extras = {}) {
  return {
    method: metodo,
    headers: { 'Content-Type': 'application/json', ...extras },
    body: JSON.stringify(cuerpo),
  }
}

export function catalogo({ idSucursal, texto, idCategoria, soloConStock, numero, tamano }) {
  const parametros = new URLSearchParams({ idSucursal: String(idSucursal) })

  if (texto) parametros.set('texto', texto)
  if (idCategoria) parametros.set('idCategoria', String(idCategoria))
  if (soloConStock) parametros.set('soloConStock', 'true')
  if (numero) parametros.set('numero', String(numero))
  if (tamano) parametros.set('tamano', String(tamano))

  return pedir(`/api/portal/catalogo?${parametros}`)
}

export function historial({ idSucursal, estado, pagina, tamano } = {}) {
  const parametros = new URLSearchParams()

  if (idSucursal) parametros.set('idSucursal', String(idSucursal))
  if (estado) parametros.set('estado', estado)
  if (pagina) parametros.set('pagina', String(pagina))
  if (tamano) parametros.set('tamano', String(tamano))

  const consulta = parametros.toString()
  return pedir(`/api/portal/pedidos${consulta ? `?${consulta}` : ''}`)
}

export function obtener(idPedido) {
  return pedir(`/api/portal/pedidos/${idPedido}`)
}

/**
 * Abre el borrador de la sucursal, o devuelve el que ya estaba empezado. Llamarlo
 * dos veces no deja dos carritos a medias.
 */
export function abrir(datos) {
  return pedir('/api/portal/pedidos', conCuerpo('POST', datos))
}

export function actualizar(idPedido, datos) {
  return pedir(`/api/portal/pedidos/${idPedido}`, conCuerpo('PUT', datos))
}

/**
 * Agrega la modalidad o corrige su cantidad: el mismo renglón, no uno nuevo. El
 * precio no viaja porque no lo pone el navegador.
 */
export function guardarRenglon(idPedido, renglon) {
  return pedir(`/api/portal/pedidos/${idPedido}/renglones`, conCuerpo('PUT', renglon))
}

export function quitarRenglon(idPedido, idRenglon) {
  return pedir(`/api/portal/pedidos/${idPedido}/renglones/${idRenglon}`, { method: 'DELETE' })
}

/**
 * Confirma el pedido. `totalAceptado` es el total que el usuario vio: si el
 * servidor recalcula otro responde 409 con el nuevo, y hay que volver a confirmar
 * con ese. La clave de idempotencia hace que un reintento por conexión inestable
 * devuelva el pedido ya creado en lugar de numerarlo dos veces.
 */
export function confirmar(idPedido, totalAceptado, clave) {
  return pedir(
    `/api/portal/pedidos/${idPedido}/confirmacion`,
    conCuerpo('POST', { totalAceptado }, clave ? { 'Idempotency-Key': clave } : {}),
  )
}

export function cancelar(idPedido, motivo) {
  return pedir(`/api/portal/pedidos/${idPedido}/cancelacion`, conCuerpo('POST', { motivo }))
}

/**
 * La propuesta vigente del pedido, o `null` si no hay ninguna. Preguntar por una
 * propuesta que no existe es lo normal en un pedido que avanzó bien, así que el
 * servidor responde 204 y acá eso no es un error.
 */
export function propuesta(idPedido) {
  return pedir(`/api/portal/pedidos/${idPedido}/propuesta`)
}

/**
 * Acepta la reducción. Los precios no se recalculan: el total nuevo son las
 * cantidades propuestas por los precios que ya se habían congelado.
 */
export function aceptarPropuesta(idPedido) {
  return pedir(`/api/portal/pedidos/${idPedido}/propuesta/aceptacion`, { method: 'POST' })
}

export function rechazarPropuesta(idPedido, motivo) {
  return pedir(
    `/api/portal/pedidos/${idPedido}/propuesta/rechazo`,
    conCuerpo('POST', { motivo }),
  )
}
