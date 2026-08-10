import { authenticatedRequest } from './authClient.js'

/**
 * Toma de pedidos del vendedor de calle.
 *
 * A diferencia del portal, acá el comercio **sí** viaja: el vendedor lo elige de
 * su cartera. Que sea suyo no lo decide esta pantalla — el backend cruza el
 * cliente contra la cartera asignada y contra el alcance de sucursal del
 * vendedor, y rechaza lo que no corresponde. Si la restricción viviera acá,
 * entrar por Web Core la saltearía.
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

export function catalogo({ idCliente, idSucursal, texto, soloConStock, numero, tamano }) {
  const parametros = new URLSearchParams({
    idCliente: String(idCliente),
    idSucursal: String(idSucursal),
  })

  if (texto) parametros.set('texto', texto)
  if (soloConStock) parametros.set('soloConStock', 'true')
  if (numero) parametros.set('numero', String(numero))
  if (tamano) parametros.set('tamano', String(tamano))

  return pedir(`/api/pedidos/catalogo?${parametros}`)
}

export function abrir(datos) {
  return pedir('/api/pedidos', conCuerpo('POST', datos))
}

export function guardarRenglon(idPedido, renglon) {
  return pedir(`/api/pedidos/${idPedido}/renglones`, conCuerpo('PUT', renglon))
}

export function quitarRenglon(idPedido, idRenglon) {
  return pedir(`/api/pedidos/${idPedido}/renglones/${idRenglon}`, { method: 'DELETE' })
}

/**
 * La clave de idempotencia no es opcional en la calle: la conexión se corta a
 * mitad de la confirmación con más frecuencia que en una oficina, y sin clave un
 * reintento numeraría el pedido dos veces.
 */
export function confirmar(idPedido, totalAceptado, clave) {
  return pedir(
    `/api/pedidos/${idPedido}/confirmacion`,
    conCuerpo('POST', { totalAceptado }, { 'Idempotency-Key': clave }),
  )
}

export function cancelar(idPedido, motivo) {
  return pedir(`/api/pedidos/${idPedido}/cancelacion`, conCuerpo('POST', { motivo }))
}
