import { authenticatedRequest } from './authClient.js'

/**
 * Cartera del vendedor: sus comercios y, en cada uno, las sucursales donde puede
 * operar.
 *
 * El vendedor no viaja como parámetro: el backend lo resuelve desde la sesión y
 * cruza su alcance de sucursal con las sucursales habilitadas de cada cliente.
 * Un comercio sin sucursales en la respuesta está en la cartera pero no se puede
 * atender, y eso hay que mostrarlo como tal: una lista vacía se ve igual que
 * "todavía no cargaron nada".
 */
export async function cartera() {
  const response = await authenticatedRequest('/api/portal/cartera-vendedor')

  const cuerpo = await response.json().catch(() => null)

  if (!response.ok) {
    throw new Error(cuerpo?.title ?? 'No se pudo consultar la cartera.')
  }

  return cuerpo ?? []
}
