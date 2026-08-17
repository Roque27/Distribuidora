import { authenticatedRequest } from './authClient.js'
import { ApiError } from './catalogoClient.js'

const base = '/api/logistica/pedidos'

/**
 * Ciclo logístico del pedido: aprobar reservando, negociar una propuesta cuando
 * falta mercadería, preparar y despachar.
 *
 * La política es más estrecha que la de tomar pedidos. Un vendedor carga un
 * pedido pero no decide a qué otro pedido se le quita el stock, así que estas
 * rutas pueden responder 403 a un usuario que sí puede ver la bandeja comercial.
 */
async function pedir(path, options = {}) {
  const response = await authenticatedRequest(path, options)

  if (response.status === 204) {
    return null
  }

  const cuerpo = await response.json().catch(() => null)

  if (!response.ok) {
    const error = new ApiError(
      cuerpo?.title ?? 'No se pudo completar la operación.',
      cuerpo?.type ?? null,
      response.status,
    )

    // El detalle de faltantes viaja dentro del problema. Perderlo dejaría a
    // quien aprueba con un "no alcanza el stock" que no dice de qué ni por
    // cuánto, y obligaría a buscarlo producto por producto.
    error.faltantes = cuerpo?.faltantes ?? []
    throw error
  }

  return cuerpo
}

function enviarJson(path, datos, encabezados) {
  return pedir(path, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', ...encabezados },
    body: JSON.stringify(datos),
  })
}

export const logistica = {
  /**
   * Aprueba reservando todos los renglones, o ninguno. La clave de idempotencia
   * se genera por intento: un reintento por conexión inestable devuelve la
   * aprobación ya hecha en lugar de reservar dos veces.
   */
  aprobar: (idPedido, idDeposito) =>
    enviarJson(
      `${base}/${idPedido}/aprobacion`,
      { idDeposito },
      { 'Idempotency-Key': crypto.randomUUID() },
    ),

  /**
   * Emite la propuesta reducida. `reducciones` recorta todavía más de lo que el
   * stock obliga: administración puede ofrecer menos de lo disponible, nunca
   * más.
   */
  proponer: (idPedido, idDeposito, reducciones) =>
    enviarJson(`${base}/${idPedido}/propuesta`, { idDeposito, reducciones }),

  obtenerPropuesta: (idPedido) => pedir(`${base}/${idPedido}/propuesta`),

  iniciarPreparacion: (idPedido) => enviarJson(`${base}/${idPedido}/preparacion`, {}),

  /**
   * Separa de verdad: abre los empaques mínimos para que el depósito quede con
   * la mercadería en la forma que el despacho necesita.
   */
  confirmarPreparacion: (idPedido) =>
    enviarJson(`${base}/${idPedido}/preparacion/confirmacion`, {}),

  despachar: (idPedido) => enviarJson(`${base}/${idPedido}/despacho`, {}),

  /** Libera las reservas. La existencia física no cambia: liberar no es devolver. */
  cancelar: (idPedido, motivo) => enviarJson(`${base}/${idPedido}/cancelacion`, { motivo }),
}

/**
 * Las etapas de la bandeja operativa, en el orden del ciclo.
 *
 * Cada una junta los estados en los que hay el mismo trabajo por hacer:
 * preparación cubre el aprobado que todavía nadie tocó y el que ya está en
 * curso, porque quien mira la bandeja del depósito quiere ver los dos.
 */
export const ETAPAS = [
  {
    clave: 'aprobacion',
    titulo: 'Aprobación',
    estados: ['INGRESADO'],
    ayuda:
      'Aprobar reserva la mercadería en un depósito y la saca de lo disponible. Si no alcanza,'
      + ' se le puede proponer al cliente una versión reducida.',
  },
  {
    clave: 'preparacion',
    titulo: 'Preparación',
    estados: ['APROBADO', 'EN_PREPARACION'],
    ayuda:
      'Confirmar la preparación separa de verdad: abre los empaques mínimos necesarios y deja'
      + ' registrado qué se entregó por cada renglón.',
  },
  {
    clave: 'despacho',
    titulo: 'Despacho',
    estados: ['PREPARADO'],
    ayuda: 'Despachar genera los egresos y consume las reservas en una sola transacción.',
  },
  {
    clave: 'ajustes',
    titulo: 'Ajustes pendientes',
    estados: ['AJUSTE_PENDIENTE', 'PROPUESTA_VENCIDA'],
    ayuda:
      'La propuesta la responde quien creó el pedido. Vence a las 24 horas y un barrido horario'
      + ' libera sus reservas temporales.',
  },
]
