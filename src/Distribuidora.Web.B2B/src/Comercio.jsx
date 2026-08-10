import { useCallback, useEffect, useState } from 'react'
import {
  abrir,
  cancelar,
  catalogo,
  confirmar,
  guardarRenglon,
  historial,
  quitarRenglon,
} from './pedidosClient.js'

const TAMANO_CATALOGO = 20

const moneda = new Intl.NumberFormat('es-AR', {
  style: 'currency',
  currency: 'ARS',
  minimumFractionDigits: 2,
})

/**
 * Clave estable de una modalidad. El granel no tiene presentación, así que el
 * identificador de producto solo no alcanza: un mismo producto puede estar en el
 * carrito por unidad, por pack y a granel.
 */
function claveModalidad(idProducto, idPresentacion) {
  return `${idProducto}:${idPresentacion ?? 'granel'}`
}

function cantidadInicial(modalidad) {
  return modalidad.esGranel ? Number(modalidad.cantidadMinima ?? 1) : 1
}

/**
 * Catálogo, carrito e historial de un comercio en una sucursal.
 *
 * El carrito **es el borrador del servidor**, no una lista en memoria: agregar un
 * renglón es una llamada, y el precio de cada línea vuelve cotizado. Si el
 * navegador guardara el carrito, un comercio que cambia de pantalla en el medio
 * de la compra la perdería, y los precios que viera podrían no ser los que se
 * cobran.
 */
function Comercio({ idSucursal, puedeComprar }) {
  const [productos, setProductos] = useState([])
  const [pagina, setPagina] = useState(1)
  const [hayMas, setHayMas] = useState(false)
  const [texto, setTexto] = useState('')
  const [busqueda, setBusqueda] = useState('')
  const [soloConStock, setSoloConStock] = useState(false)

  // Arranca en true porque la primera carga ya está en camino. Lo enciende quien
  // cambia la búsqueda, el filtro o la página, y lo apaga el efecto cuando llega
  // la respuesta: encenderlo dentro del efecto sería un setState sincrónico que
  // dispara un render en cascada.
  const [cargandoCatalogo, setCargandoCatalogo] = useState(true)

  const [pedido, setPedido] = useState(null)
  const [cantidades, setCantidades] = useState({})
  const [ocupado, setOcupado] = useState(false)
  const [error, setError] = useState('')
  const [aviso, setAviso] = useState('')

  const [pedidos, setPedidos] = useState([])
  const [motivo, setMotivo] = useState('')

  const cargarHistorial = useCallback(async () => {
    if (!idSucursal) {
      return
    }

    try {
      const respuesta = await historial({ idSucursal, tamano: 10 })
      setPedidos(respuesta.elementos)
    } catch (fallo) {
      setError(fallo.message)
    }
  }, [idSucursal])

  useEffect(() => {
    if (!idSucursal) {
      return undefined
    }

    // La bandera descarta la respuesta de una búsqueda que quedó vieja. Sin
    // ella, escribir rápido deja que una consulta anterior conteste última y
    // pise en pantalla al resultado que se está esperando.
    let vigente = true

    catalogo({
      idSucursal,
      texto: busqueda,
      soloConStock,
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
          setCargandoCatalogo(false)
        }
      })

    return () => {
      vigente = false
    }
  }, [idSucursal, busqueda, soloConStock, pagina])

  useEffect(() => {
    cargarHistorial()
  }, [cargarHistorial])

  // Cambiar de sucursal cambia de carrito: el borrador es por cliente y sucursal.
  useEffect(() => {
    setPedido(null)
    setPagina(1)
  }, [idSucursal])

  async function conCarrito(accion) {
    setOcupado(true)
    setError('')
    setAviso('')

    try {
      let actual = pedido

      if (!actual) {
        actual = await abrir({ idSucursal: Number(idSucursal) })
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

  function quitar(idRenglon) {
    return conCarrito((actual) => quitarRenglon(actual.idPedido, idRenglon))
  }

  /**
   * Confirma con el total que está en pantalla. Si el servidor recalculó otro
   * responde 409 y hay que aceptarlo de nuevo: no se reintenta solo, porque el
   * punto de la regla es que alguien vea el número nuevo.
   */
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
      await cargarHistorial()
    } catch (fallo) {
      if (fallo.tipo === 'total_cambiado') {
        setError(`${fallo.message} Revisá el carrito y confirmá de nuevo.`)
        await conCarrito((actual) => actual)
      } else {
        setError(fallo.message)
      }
    } finally {
      setOcupado(false)
    }
  }

  async function cancelarPedido(idPedido) {
    if (!motivo.trim()) {
      setError('Para cancelar hace falta un motivo.')
      return
    }

    setOcupado(true)
    setError('')

    try {
      await cancelar(idPedido, motivo.trim())
      setMotivo('')

      if (pedido?.idPedido === idPedido) {
        setPedido(null)
      }

      await cargarHistorial()
    } catch (fallo) {
      setError(fallo.message)
    } finally {
      setOcupado(false)
    }
  }

  function buscar(event) {
    event.preventDefault()
    setCargandoCatalogo(true)
    setPagina(1)
    setBusqueda(texto.trim())
  }

  function irA(numero) {
    setCargandoCatalogo(true)
    setPagina(numero)
  }

  return (
    <>
      {error && <p className="form-error" role="alert">{error}</p>}
      {aviso && <p className="form-success" role="status">{aviso}</p>}

      <section aria-labelledby="catalogo-title">
        <p className="eyebrow">Catálogo</p>
        <h3 id="catalogo-title">Qué podés comprar en esta sucursal</h3>

        <form onSubmit={buscar}>
          <label htmlFor="buscar">Buscar por nombre o código</label>
          <input id="buscar" value={texto} onChange={(e) => setTexto(e.target.value)} />
          <label htmlFor="con-stock">
            <input
              id="con-stock"
              type="checkbox"
              checked={soloConStock}
              onChange={(e) => {
                setCargandoCatalogo(true)
                setPagina(1)
                setSoloConStock(e.target.checked)
              }}
            />
            Solo lo que hay disponible
          </label>
          <button type="submit" disabled={cargandoCatalogo}>
            {cargandoCatalogo ? 'Buscando' : 'Buscar'}
          </button>
        </form>

        {productos.length === 0 ? (
          <p className="status">
            {cargandoCatalogo ? 'Cargando el catálogo.' : 'No hay productos que coincidan.'}
          </p>
        ) : (
          <ul className="catalogo">
            {productos.map((producto) => (
              <li key={producto.idProducto}>
                <strong>{producto.nombre}</strong>
                <span className="role">
                  {producto.codigo}
                  {producto.categoria ? ` · ${producto.categoria}` : ''}
                </span>
                <ul className="modalidades">
                  {producto.modalidades.map((modalidad) => {
                    const clave = claveModalidad(producto.idProducto, modalidad.idPresentacion)
                    return (
                      <li key={clave}>
                        <span>
                          {modalidad.esGranel
                            ? `A granel por ${modalidad.unidad?.toLowerCase() ?? 'unidad'}`
                            : `${modalidad.nombre} · ${modalidad.sku}`}
                        </span>
                        <span>{moneda.format(modalidad.precio)}</span>
                        {/* La señal es booleana: el portal no muestra cantidades. */}
                        <span className="role">
                          {modalidad.hayStock ? 'Disponible' : 'Sin stock ahora'}
                        </span>
                        <input
                          type="number"
                          aria-label={`Cantidad de ${producto.nombre}`}
                          min={modalidad.esGranel ? modalidad.cantidadMinima ?? 0 : 1}
                          step={modalidad.esGranel ? modalidad.incremento ?? 1 : 1}
                          value={cantidades[clave] ?? cantidadInicial(modalidad)}
                          onChange={(e) =>
                            setCantidades({ ...cantidades, [clave]: e.target.value })
                          }
                        />
                        <button
                          type="button"
                          onClick={() => agregar(producto, modalidad)}
                          disabled={ocupado || !puedeComprar}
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
            disabled={pagina === 1 || cargandoCatalogo}
          >
            Anterior
          </button>
          <button
            type="button"
            className="quiet-action"
            onClick={() => irA(pagina + 1)}
            disabled={!hayMas || cargandoCatalogo}
          >
            Siguiente
          </button>
        </div>
      </section>

      <section aria-labelledby="carrito-title">
        <p className="eyebrow">Carrito</p>
        <h3 id="carrito-title">Pedido en preparación</h3>

        {!pedido || pedido.renglones.length === 0 ? (
          <p className="status">Todavía no agregaste nada.</p>
        ) : (
          <>
            <ul className="renglones">
              {pedido.renglones.map((renglon) => (
                <li key={renglon.idRenglon}>
                  <span>
                    {renglon.nombreProducto ?? `Producto ${renglon.idProducto}`}
                    {renglon.nombrePresentacion ? ` · ${renglon.nombrePresentacion}` : ' · a granel'}
                  </span>
                  <span>{renglon.cantidad}</span>
                  <span>{moneda.format(renglon.subtotal)}</span>
                  {renglon.problema && (
                    <span className="form-error" role="alert">{renglon.problema}</span>
                  )}
                  <button type="button" onClick={() => quitar(renglon.idRenglon)} disabled={ocupado}>
                    Quitar
                  </button>
                </li>
              ))}
            </ul>

            <p>
              <strong>Total: {moneda.format(pedido.total)}</strong>
            </p>

            {pedido.renglones.some((renglon) => renglon.problema) && (
              <p className="form-error" role="alert">
                Hay renglones que dejaron de cotizarse. Quitalos para poder confirmar.
              </p>
            )}

            <div className="actions">
              <button
                type="button"
                onClick={confirmarPedido}
                disabled={ocupado || pedido.renglones.some((renglon) => renglon.problema)}
              >
                Confirmar pedido
              </button>
              <button
                type="button"
                className="quiet-action"
                onClick={() => cancelarPedido(pedido.idPedido)}
                disabled={ocupado}
              >
                Cancelar borrador
              </button>
            </div>
          </>
        )}
      </section>

      <section aria-labelledby="historial-title">
        <p className="eyebrow">Historial</p>
        <h3 id="historial-title">Tus pedidos</h3>

        {pedidos.length === 0 ? (
          <p className="status">Todavía no hiciste ningún pedido.</p>
        ) : (
          <>
            <label htmlFor="motivo">Motivo, si vas a cancelar alguno</label>
            <input id="motivo" value={motivo} onChange={(e) => setMotivo(e.target.value)} />
            <ul className="renglones">
              {pedidos.map((registro) => (
                <li key={registro.idPedido}>
                  <span>{registro.numero ?? 'Borrador'}</span>
                  <span>{registro.estado}</span>
                  <span>{moneda.format(registro.total)}</span>
                  <span className="role">
                    {new Date(registro.fechaDocumento).toLocaleDateString('es-AR')}
                  </span>
                  {registro.estado !== 'CANCELADO' && (
                    <button
                      type="button"
                      className="quiet-action"
                      onClick={() => cancelarPedido(registro.idPedido)}
                      disabled={ocupado}
                    >
                      Cancelar
                    </button>
                  )}
                </li>
              ))}
            </ul>
          </>
        )}
      </section>
    </>
  )
}

export default Comercio
