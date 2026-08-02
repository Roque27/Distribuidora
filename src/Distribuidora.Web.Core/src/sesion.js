import { createContext, useContext } from 'react'

export const SesionContexto = createContext({ user: null, puedeAdministrar: false })

export function useSesion() {
  return useContext(SesionContexto)
}
