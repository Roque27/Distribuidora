import { useEffect, useState } from 'react'

/**
 * Carga un recurso de la API y expone su estado.
 *
 * El estado de carga se deriva comparando la clave de las dependencias contra
 * la del último resultado recibido, en lugar de llamar a setState al entrar al
 * efecto. Hacerlo dentro del efecto provoca renders en cascada.
 */
export function useRecurso(cargar, dependencias = []) {
  const [version, setVersion] = useState(0)
  const clave = JSON.stringify([...dependencias, version])
  const [resultado, setResultado] = useState({ clave: null, datos: null, error: '' })

  useEffect(() => {
    let vigente = true

    cargar()
      .then((datos) => {
        if (vigente) {
          setResultado({ clave, datos, error: '' })
        }
      })
      .catch((fallo) => {
        if (vigente) {
          setResultado({ clave, datos: null, error: fallo.message })
        }
      })

    return () => {
      vigente = false
    }
    // `cargar` se recrea en cada render; la identidad de la petición es `clave`.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [clave])

  const cargando = resultado.clave !== clave

  return {
    datos: cargando ? null : resultado.datos,
    cargando,
    error: cargando ? '' : resultado.error,
    recargar: () => setVersion((anterior) => anterior + 1),
  }
}
