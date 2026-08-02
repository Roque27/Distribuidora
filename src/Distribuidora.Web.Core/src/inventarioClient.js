import { authenticatedRequest } from './authClient.js'
import { ApiError } from './catalogoClient.js'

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

/**
 * Las operaciones que mueven inventario viajan con una clave de idempotencia
 * generada por el cliente (decisión D005). Un reintento por conexión inestable
 * devuelve la respuesta original en lugar de duplicar el movimiento.
 */
function operar(path, cuerpo) {
  return pedir(path, {
    method: 'POST',
    headers: {
      'Content-Type': 'application/json',
      'Idempotency-Key': crypto.randomUUID(),
    },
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

export const organizacion = {
  empresa: () => pedir('/api/organizacion/empresa'),
  guardarEmpresa: (datos) =>
    pedir('/api/organizacion/empresa', {
      method: 'PUT',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(datos),
    }),
  sucursales: () => pedir('/api/organizacion/sucursales'),
  crearSucursal: (datos) =>
    pedir('/api/organizacion/sucursales', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(datos),
    }),
  depositos: (idSucursal) => pedir(`/api/organizacion/depositos${consulta({ idSucursal })}`),
  crearDeposito: (datos) =>
    pedir('/api/organizacion/depositos', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(datos),
    }),
  activarDeposito: (id) => pedir(`/api/organizacion/depositos/${id}/activar`, { method: 'POST' }),
  inactivarDeposito: (id) => pedir(`/api/organizacion/depositos/${id}/inactivar`, { method: 'POST' }),
  motivosAjuste: () => pedir('/api/organizacion/motivos-ajuste'),
  asignarAlcance: (datos) =>
    pedir('/api/organizacion/alcance', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(datos),
    }),
}

export const inventario = {
  existencias: (filtros) => pedir(`/api/inventario/existencias${consulta(filtros)}`),
  movimientos: (filtros) => pedir(`/api/inventario/movimientos${consulta(filtros)}`),
  composicion: (idProducto, idDeposito) =>
    pedir(`/api/inventario/composicion${consulta({ idProducto, idDeposito })}`),
  ingresar: (datos) => operar('/api/inventario/ingresos', datos),
  egresar: (datos) => operar('/api/inventario/egresos', datos),
  ajustar: (datos) => operar('/api/inventario/ajustes', datos),
  transferir: (datos) => operar('/api/inventario/transferencias', datos),
  abrirEmpaque: (datos) => operar('/api/inventario/aperturas/empaques', datos),
  abrirContenedor: (datos) => operar('/api/inventario/aperturas/contenedores', datos),
}

export const ETIQUETAS_MOVIMIENTO = {
  INGRESO: 'Ingreso',
  EGRESO: 'Egreso',
  AJUSTE: 'Ajuste',
  TRANSFERENCIA_SALIDA: 'Transferencia (salida)',
  TRANSFERENCIA_ENTRADA: 'Transferencia (entrada)',
  APERTURA: 'Apertura',
}
