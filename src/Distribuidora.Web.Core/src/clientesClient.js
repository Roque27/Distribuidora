import { authenticatedRequest } from './authClient.js'
import { ApiError } from './catalogoClient.js'

const base = '/api/clientes'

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

export const clientes = {
  buscar: (filtros) => pedir(`${base}${consulta(filtros)}`),
  obtener: (id) => pedir(`${base}/${id}`),
  crear: (datos) => enviarJson(base, 'POST', datos),
  actualizar: (id, datos) => enviarJson(`${base}/${id}`, 'PUT', datos),
  activar: (id) => pedir(`${base}/${id}/activacion`, { method: 'POST' }),
  inactivar: (id) => pedir(`${base}/${id}/activacion`, { method: 'DELETE' }),

  contactos: (id) => pedir(`${base}/${id}/contactos`),
  crearContacto: (id, datos) => enviarJson(`${base}/${id}/contactos`, 'POST', datos),
  actualizarContacto: (id, idContacto, datos) =>
    enviarJson(`${base}/${id}/contactos/${idContacto}`, 'PUT', datos),
  activarContacto: (idContacto) =>
    pedir(`${base}/contactos/${idContacto}/activacion`, { method: 'POST' }),
  inactivarContacto: (idContacto) => pedir(`${base}/contactos/${idContacto}`, { method: 'DELETE' }),

  domicilios: (id) => pedir(`${base}/${id}/domicilios`),
  crearDomicilio: (id, datos) => enviarJson(`${base}/${id}/domicilios`, 'POST', datos),
  actualizarDomicilio: (id, idDomicilio, datos) =>
    enviarJson(`${base}/${id}/domicilios/${idDomicilio}`, 'PUT', datos),
  activarDomicilio: (idDomicilio) =>
    pedir(`${base}/domicilios/${idDomicilio}/activacion`, { method: 'POST' }),
  inactivarDomicilio: (idDomicilio) => pedir(`${base}/domicilios/${idDomicilio}`, { method: 'DELETE' }),

  sucursales: (id) => pedir(`${base}/${id}/sucursales`),
  habilitarSucursal: (id, datos) => enviarJson(`${base}/${id}/sucursales`, 'PUT', datos),
  revocarSucursal: (id, idSucursal) =>
    pedir(`${base}/${id}/sucursales/${idSucursal}`, { method: 'DELETE' }),

  asignaciones: (id, tipo) => pedir(`${base}/${id}/asignaciones/${tipo}`),
  asignar: (id, tipo, datos) => enviarJson(`${base}/${id}/asignaciones/${tipo}`, 'POST', datos),

  /**
   * Terminar la asignación no la borra: queda con su tramo cerrado, que es lo
   * que permite saber después quién atendía al cliente en cada momento.
   */
  cerrarAsignacion: (tipo, idAsignacion, hasta) =>
    enviarJson(`${base}/asignaciones/${tipo}/${idAsignacion}/cierre`, 'POST', { hasta }),

  sucursalesOperables: (id, idUsuario) =>
    pedir(`${base}/${id}/sucursales-operables${consulta({ idUsuario })}`),
}

export const TIPOS_DOMICILIO = [
  { clave: 'esComercial', titulo: 'Comercial' },
  { clave: 'esFacturacion', titulo: 'Facturación' },
  { clave: 'esEntrega', titulo: 'Entrega' },
]

/**
 * Avisos que la historia pide mostrar en el padrón. Se calculan con lo que ya
 * trae la grilla: pedir el detalle de cada cliente para poder avisar sería una
 * consulta por fila.
 */
export function avisosDeCliente(fila) {
  const avisos = []

  if (!fila.listaActiva) {
    avisos.push('La lista asignada está inactiva: el cliente no puede cotizar.')
  }

  if (fila.vendedorInactivo) {
    avisos.push('El vendedor asignado está inactivo: queda pendiente de reasignación.')
  }

  if (!fila.sucursalPrincipal) {
    avisos.push('No tiene sucursal principal habilitada.')
  }

  return avisos
}

export function formatearDomicilio(domicilio) {
  const linea = [domicilio.calle, domicilio.numero].filter(Boolean).join(' ')
  const detalle = [domicilio.piso, domicilio.departamento].filter(Boolean).join(' ')
  const zona = [domicilio.localidad, domicilio.provincia, domicilio.codigoPostal]
    .filter(Boolean)
    .join(', ')

  return [linea, detalle, zona].filter(Boolean).join(' · ')
}

export function formatearFecha(valor) {
  if (!valor) {
    return 'sin fin'
  }

  return new Date(valor).toLocaleDateString(undefined, {
    year: 'numeric',
    month: '2-digit',
    day: '2-digit',
  })
}
