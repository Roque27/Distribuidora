import { useEffect, useState } from 'react'
import {
  abrir,
  cancelar,
  catalogo,
  confirmar,
  guardarRenglon,
  quitarRenglon,
} from './pedidosClient.js'

const TAMANO_CATALOGO = 15

const moneda = new Intl.NumberFormat('es-AR', {
  style: 'currency',
  currency: 'ARS',
  minimumFractionDigits: 2,
})

function claveModalidad(idProducto, idPresentacion) {
  return `${idProducto}:${idPresentacion ?? 'granel'}`
}

function cantidadInicial(modalidad) {
  return modalidad.esGranel ? Number(modalidad.cantidadMinima ?? 1) : 1
}

/**
 * Toma de pedidos en el mostrador del comercio.
 *
 * El borrador vive en el servidor y no en el teléfono. Es a propósito: el
 * vendedor cambia de pantalla, se le corta la señal o cierra la aplicación en el
 * medio de la visita, y un carrito en memoria se pierde entero. Volver a abrir el
 * pedido del mismo comercio devuelve el que estaba empezado.
 */
function TomaPedido({ cliente, idSucursal }) {
  const [productos, setProductos] = useState([])
  const [pagina, setPagina] = useState(1)
  const [hayMas, setHayMas] = useState(false)
  const [texto, setTexto] = useState('')
  const [busqueda, setBusqueda] = useState('')

  // Arranca en true porque la primera carga ya está en camino. Lo enciende quien
  // cambia la búsqueda o la página, y lo apaga el efecto cuando la respuesta
  // llega: encenderlo dentro del efecto sería un setState sincrónico que dispara
  // un render en cascada.
  const [cargando, setCargando] = useState(true)

  const [pedido, setPedido] = useState(null)
  const [cantidades, setCantidades] = useState({})
  const [ocupado, setOcupado] = useState(false)
  const [error, setError] = useState('')
  const [aviso, setAviso] = useState('')

  useEffect(() => {
    if (!cliente || !idSucursal) {
      return undefined
    }

    // La bandera descarta la respuesta de una búsqueda que quedó vieja. Sin
    // ella, escribir rápido deja que una consulta anterior conteste última y
    // pise en pantalla al resultado que el vendedor está esperando.
    let vigente = true

    catalogo({
      idCliente: cliente.idCliente,
      idSucursal,
      texto: busqueda,
      numero: pagina,
      tamano: TAMANO_CATALOGO,
    })
      .then((respuesta) => {
        if (!vigente) {
          return
        }

        setProductos(respuesta.productos)
        setHayMas(respuesta.hayMas)
        setError('')
      })
      .catch((fallo) => {
        if (vigente) {
          setError(fallo.message)
        }
      })
      .finally(() => {
        if (vigente) {
          setCargando(false)
        }
      })

    return () => {
      vigente = false
    }
  }, [cliente, idSucursal, busqueda, pagina])

  async function conCarrito(accion) {
    setOcupado(true)
    setError('')
    setAviso('')

    try {
      let actual = pedido

      if (!actual) {
        actual = await abrir({
          idCliente: cliente.idCliente,
          idSucursal: Number(idSucursal),
        })
      }

      setPedido(await accion(actual))
    } catch (fallo) {
      setError(fallo.message)
    } finally {
      setOcupado(false)
    }
  }

  function agregar(producto, modalidad) {
    const clave = claveModalidad(producto.idProducto, modalidad.idPresentacion)
    const cantidad = Number(cantidades[clave] ?? cantidadInicial(modalidad))

    return conCarrito((actual) =>
      guardarRenglon(actual.idPedido, {
        idProducto: producto.idProducto,
        idPresentacion: modalidad.idPresentacion,
        cantidad,
      }),
    )
  }

  async function confirmarPedido() {
    if (!pedido) {
      return
    }

    setOcupado(true)
    setError('')
    setAviso('')

    try {
      const confirmado = await confirmar(pedido.idPedido, pedido.total, crypto.randomUUID())
      setAviso(`Pedido ${confirmado.numero} ingresado.`)
      setPedido(null)
      setCantidades({})
    } catch (fallo) {
      if (fallo.tipo === 'total_cambiado') {
        // El total cambió entre lo que el vendedor mostró y el recálculo. No se
        // reconfirma solo: el comercio tiene que ver el número nuevo.
        setError(`${fallo.message} Mostrale el total nuevo y confirmá de nuevo.`)
        await conCarrito((actual) => actual)
      } else {
        setError(fallo.message)
      }
    } finally {
      setOcupado(false)
    }
  }

  async function descartar() {
    if (!pedido) {
      return
    }

    setOcupado(true)
    setError('')

    try {
      await cancelar(pedido.idPedido, 'Descartado por el vendedor en la visita.')
      setPedido(null)
      setCantidades({})
    } catch (fallo) {
      setError(fallo.message)
    } finally {
      setOcupado(false)
    }
  }

  function buscar(event) {
    event.preventDefault()
    setCargando(true)
    setPagina(1)
    setBusqueda(texto.trim())
  }

  function irA(numero) {
    setCargando(true)
    setPagina(numero)
  }

  const conProblemas = pedido?.renglones.some((renglon) => renglon.problema) ?? false

  return (
    <section aria-labelledby="toma-title">
      <p className="eyebrow">Visita</p>
      <h2 id="toma-title">{cliente.nombreComercial ?? cliente.razonSocial}</h2>

      {error && <p className="form-error" role="alert">{error}</p>}
      {aviso && <p className="form-success" role="status">{aviso}</p>}

      <form onSubmit={buscar}>
        <label htmlFor="buscar">Buscar producto</label>
        <input id="buscar" value={texto} onChange={(e) => setTexto(e.target.value)} />
        <button type="submit" disabled={cargando}>
          {cargando ? 'Buscando' : 'Buscar'}
        </button>
      </form>

      {productos.length === 0 ? (
        <p className="status">
          {cargando ? 'Cargando el catálogo.' : 'No hay productos que coincidan.'}
        </p>
      ) : (
        <ul className="catalogo">
          {productos.map((producto) => (
            <li key={producto.idProducto}>
              <strong>{producto.nombre}</strong>
              <span className="role">{producto.codigo}</span>
              <ul className="modalidades">
                {producto.modalidades.map((modalidad) => {
                  const clave = claveModalidad(producto.idProducto, modalidad.idPresentacion)
                  return (
                    <li key={clave}>
                      <span>
                        {modalidad.esGranel
                          ? `Granel por ${modalidad.unidad?.toLowerCase() ?? 'unidad'}`
                          : modalidad.nombre}
                      </span>
                      <span>{moneda.format(modalidad.precio)}</span>
                      <span className="role">
                        {modalidad.hayStock ? 'Disponible' : 'Sin stock ahora'}
                      </span>
                      <input
                        type="number"
                        aria-label={`Cantidad de ${producto.nombre}`}
                        min={modalidad.esGranel ? modalidad.cantidadMinima ?? 0 : 1}
                        step={modalidad.esGranel ? modalidad.incremento ?? 1 : 1}
                        value={cantidades[clave] ?? cantidadInicial(modalidad)}
                        onChange={(e) => setCantidades({ ...cantidades, [clave]: e.target.value })}
                      />
                      <button
                        type="button"
                        onClick={() => agregar(producto, modalidad)}
                        disabled={ocupado}
                      >
                        Agregar
                      </button>
                    </li>
                  )
                })}
              </ul>
            </li>
          ))}
        </ul>
      )}

      <div className="actions">
        <button
          type="button"
          className="quiet-action"
          onClick={() => irA(Math.max(1, pagina - 1))}
          disabled={pagina === 1 || cargando}
        >
          Anterior
        </button>
        <button
          type="button"
          className="quiet-action"
          onClick={() => irA(pagina + 1)}
          disabled={!hayMas || cargando}
        >
          Siguiente
        </button>
      </div>

      <p className="eyebrow">Pedido</p>

      {!pedido || pedido.renglones.length === 0 ? (
        <p className="status">Todavía no cargaste nada.</p>
      ) : (
        <>
          <ul className="renglones">
            {pedido.renglones.map((renglon) => (
              <li key={renglon.idRenglon}>
                <span>
                  {renglon.nombreProducto ?? `Producto ${renglon.idProducto}`}
                  {renglon.nombrePresentacion ? ` · ${renglon.nombrePresentacion}` : ' · granel'}
                </span>
                <span>{renglon.cantidad}</span>
                <span>{moneda.format(renglon.subtotal)}</span>
                {renglon.problema && (
                  <span className="form-error" role="alert">{renglon.problema}</span>
                )}
                <button
                  type="button"
                  onClick={() => conCarrito((actual) => quitarRenglon(actual.idPedido, renglon.idRenglon))}
                  disabled={ocupado}
                >
                  Quitar
                </button>
              </li>
            ))}
          </ul>

          <p>
            <strong>Total: {moneda.format(pedido.total)}</strong>
          </p>

          {conProblemas && (
            <p className="form-error" role="alert">
              Hay renglones que dejaron de cotizarse. Quitalos para poder confirmar.
            </p>
          )}

          <div className="actions">
            <button type="button" onClick={confirmarPedido} disabled={ocupado || conProblemas}>
              Confirmar
            </button>
            <button type="button" className="quiet-action" onClick={descartar} disabled={ocupado}>
              Descartar
            </button>
          </div>
        </>
      )}
    </section>
  )
}

export default TomaPedido
