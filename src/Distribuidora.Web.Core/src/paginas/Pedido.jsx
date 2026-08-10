import { useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { catalogo } from '../catalogoClient.js'
import { clientes, formatearDomicilio } from '../clientesClient.js'
import {
  claseEstado,
  ESTADOS_PEDIDO,
  ETIQUETAS_CANAL,
  ETIQUETAS_ORIGEN_PRECIO,
  formatearCantidad,
  formatearFecha,
  formatearImporte,
  pedidos,
} from '../pedidosClient.js'
import { Campo, Cargando, Mensaje, Tabla } from '../components/Ui.jsx'
import { useRecurso } from '../hooks/useRecurso.js'

const GRANEL = 'granel'

export default function Pedido() {
  const { idPedido } = useParams()

  const recurso = useRecurso(() => pedidos.obtener(idPedido), [idPedido])
  const [mensaje, setMensaje] = useState('')
  const [error, setError] = useState('')
  const [enviando, setEnviando] = useState(false)
  const [cancelando, setCancelando] = useState(false)
  const [motivo, setMotivo] = useState('')

  async function operar(accion, textoExito) {
    setEnviando(true)
    setError('')
    setMensaje('')

    try {
      await accion()
      setMensaje(textoExito)
      recurso.recargar()
      return true
    } catch (fallo) {
      setError(fallo.message)
      // Un total que cambió no es un error de carga: el borrador se recarga para
      // que la pantalla muestre el número nuevo del que se está hablando.
      if (fallo.tipo === 'total_cambiado') {
        recurso.recargar()
      }

      return false
    } finally {
      setEnviando(false)
    }
  }

  if (recurso.cargando) {
    return <Cargando />
  }

  if (!recurso.datos) {
    return (
      <section>
        <Mensaje error={recurso.error || 'El pedido no existe.'} />
        <Link to="/comercial/pedidos">Volver a la bandeja</Link>
      </section>
    )
  }

  const pedido = recurso.datos
  const esBorrador = pedido.estado === 'BORRADOR'

  return (
    <section>
      <header className="pagina-encabezado">
        <div>
          <p className="eyebrow">
            <Link to="/comercial/pedidos">Pedidos</Link>
          </p>
          <h2>{pedido.numero ?? 'Borrador sin número'}</h2>
          <div className="acciones-fila">
            <span className={claseEstado(pedido.estado)}>
              {ESTADOS_PEDIDO[pedido.estado] ?? pedido.estado}
            </span>
            <span className="etiqueta">{ETIQUETAS_CANAL[pedido.canal] ?? pedido.canal}</span>
          </div>
          <p className="ayuda">
            {pedido.razonSocialCliente ?? pedido.razonSocial} · {pedido.nombreSucursal} ·{' '}
            {formatearFecha(pedido.fechaDocumento)}
          </p>
        </div>
        {pedido.estado !== 'CANCELADO' && (
          <button
            type="button"
            className="quiet-action"
            disabled={enviando}
            onClick={() => setCancelando(true)}
          >
            Cancelar pedido
          </button>
        )}
      </header>

      <Mensaje error={error} exito={mensaje} />

      {pedido.estado === 'CANCELADO' && (
        <p className="ayuda">
          Cancelado el {formatearFecha(pedido.fechaCancelacion)}: {pedido.motivoCancelacion}
        </p>
      )}

      {esBorrador ? (
        <Entrega pedido={pedido} enviando={enviando} operar={operar} />
      ) : (
        <div className="tarjetas">
          <div className="tarjeta">
            <span className="eyebrow">Cliente</span>
            <strong>{pedido.razonSocialCliente}</strong>
            {pedido.identificacionCliente && (
              <span className="ayuda">{pedido.identificacionCliente}</span>
            )}
          </div>
          <div className="tarjeta">
            <span className="eyebrow">Entrega</span>
            <strong>{pedido.domicilioEntrega}</strong>
          </div>
          <div className="tarjeta">
            <span className="eyebrow">Confirmado</span>
            <strong>{formatearFecha(pedido.fechaConfirmacion)}</strong>
            <span className="ayuda">Los datos de arriba son la instantánea del pedido.</span>
          </div>
        </div>
      )}

      {esBorrador && <AltaRenglon pedido={pedido} enviando={enviando} operar={operar} />}

      <Renglones pedido={pedido} esBorrador={esBorrador} enviando={enviando} operar={operar} />

      {esBorrador && <PanelConfirmacion pedido={pedido} enviando={enviando} operar={operar} />}

      {cancelando && (
        <form
          className="formulario-panel"
          onSubmit={async (evento) => {
            evento.preventDefault()
            const cancelado = await operar(
              () => pedidos.cancelar(pedido.idPedido, motivo),
              'Pedido cancelado.',
            )

            if (cancelado) {
              setCancelando(false)
              setMotivo('')
            }
          }}
        >
          <h3>Cancelar el pedido</h3>
          <p className="ayuda">
            {pedido.numero
              ? `${pedido.numero} conserva su número y su historia. El inventario no se toca porque el pedido nunca lo movió.`
              : 'El borrador nunca consumió número.'}
          </p>
          <Campo etiqueta="Motivo" id="pd-motivo" ayuda="Queda registrado con la fecha y tu usuario.">
            <input
              id="pd-motivo"
              value={motivo}
              maxLength={300}
              onChange={(e) => setMotivo(e.target.value)}
              required
            />
          </Campo>
          <div className="acciones-formulario">
            <button type="submit" disabled={enviando}>Confirmar la cancelación</button>
            <button type="button" className="quiet-action" onClick={() => setCancelando(false)}>
              Volver
            </button>
          </div>
        </form>
      )}
    </section>
  )
}

function Entrega({ pedido, enviando, operar }) {
  const domicilios = useRecurso(() => clientes.domicilios(pedido.idCliente), [pedido.idCliente])
  const [idDomicilio, setIdDomicilio] = useState(pedido.idDomicilioEntrega ?? '')
  const [fechaPrometida, setFechaPrometida] = useState(pedido.fechaPrometida ?? '')
  const [observacion, setObservacion] = useState(pedido.observacion ?? '')

  const deEntrega = (domicilios.datos ?? []).filter((d) => d.activo && d.esEntrega)

  return (
    <form
      className="formulario-panel"
      onSubmit={async (evento) => {
        evento.preventDefault()
        await operar(
          () =>
            pedidos.actualizar(pedido.idPedido, {
              idDomicilioEntrega: idDomicilio ? Number(idDomicilio) : null,
              fechaPrometida: fechaPrometida || null,
              observacion: observacion || null,
            }),
          'Datos de entrega guardados.',
        )
      }}
    >
      <h3>Entrega</h3>
      <div className="formulario-grilla">
        <Campo etiqueta="Domicilio" id="en-domicilio" ayuda="Tiene que ser un domicilio de entrega activo.">
          <select
            id="en-domicilio"
            value={idDomicilio}
            onChange={(e) => setIdDomicilio(e.target.value)}
            required
          >
            <option value="">Elegir</option>
            {deEntrega.map((domicilio) => (
              <option key={domicilio.idDomicilio} value={domicilio.idDomicilio}>
                {formatearDomicilio(domicilio)}
                {domicilio.esEntregaPredeterminado ? ' (predeterminado)' : ''}
              </option>
            ))}
          </select>
        </Campo>
        <Campo
          etiqueta="Fecha prometida"
          id="en-fecha"
          ayuda="Es una solicitud, no un compromiso: eso lo toma la aprobación."
        >
          <input
            id="en-fecha"
            type="date"
            value={fechaPrometida}
            onChange={(e) => setFechaPrometida(e.target.value)}
          />
        </Campo>
        <Campo etiqueta="Observación" id="en-observacion">
          <input
            id="en-observacion"
            value={observacion}
            maxLength={500}
            onChange={(e) => setObservacion(e.target.value)}
          />
        </Campo>
      </div>

      <Mensaje error={domicilios.error} />

      {!domicilios.cargando && deEntrega.length === 0 && (
        <p className="form-error" role="alert">
          El cliente no tiene domicilios de entrega activos. Hay que cargar uno desde su ficha antes
          de confirmar.
        </p>
      )}

      <div className="acciones-formulario">
        <button type="submit" disabled={enviando}>Guardar entrega</button>
      </div>
    </form>
  )
}

/**
 * Agregar un renglón informa qué y cuánto. El precio no viaja: lo resuelve la
 * cotización del servidor contra la lista del cliente y la sucursal del pedido.
 */
function AltaRenglon({ pedido, enviando, operar }) {
  const [busqueda, setBusqueda] = useState('')
  const [idProducto, setIdProducto] = useState('')
  const [modalidad, setModalidad] = useState('')
  const [cantidad, setCantidad] = useState('1')

  const encontrados = useRecurso(
    () => catalogo.productos.buscar({ texto: busqueda, vendible: true, estado: 'ACTIVO', tamano: 25 }),
    [busqueda],
  )

  const producto = (encontrados.datos?.elementos ?? []).find(
    (candidato) => String(candidato.idProducto) === idProducto,
  )

  const presentaciones = useRecurso(
    () => (idProducto ? catalogo.productos.presentaciones(idProducto) : Promise.resolve([])),
    [idProducto],
  )

  return (
    <form
      className="formulario-panel"
      onSubmit={async (evento) => {
        evento.preventDefault()
        const agregado = await operar(
          () =>
            pedidos.guardarRenglon(pedido.idPedido, {
              idProducto: Number(idProducto),
              idPresentacion: modalidad === GRANEL ? null : Number(modalidad),
              cantidad: Number(cantidad),
            }),
          'Renglón agregado.',
        )

        if (agregado) {
          setCantidad('1')
        }
      }}
    >
      <h3>Agregar producto</h3>
      <div className="formulario-grilla">
        <Campo etiqueta="Buscar" id="re-buscar">
          <input
            id="re-buscar"
            value={busqueda}
            onChange={(e) => setBusqueda(e.target.value)}
            placeholder="Nombre o código"
          />
        </Campo>
        <Campo etiqueta="Producto" id="re-producto">
          <select
            id="re-producto"
            value={idProducto}
            onChange={(e) => {
              setIdProducto(e.target.value)
              setModalidad('')
            }}
            required
          >
            <option value="">Elegir</option>
            {(encontrados.datos?.elementos ?? []).map((candidato) => (
              <option key={candidato.idProducto} value={candidato.idProducto}>
                {candidato.codigo} · {candidato.nombre}
              </option>
            ))}
          </select>
        </Campo>
        <Campo
          etiqueta="Modalidad"
          id="re-modalidad"
          ayuda="Cada modalidad tiene su precio: no se deduce de otra."
        >
          <select
            id="re-modalidad"
            value={modalidad}
            onChange={(e) => setModalidad(e.target.value)}
            disabled={!idProducto || presentaciones.cargando}
            required
          >
            <option value="">Elegir</option>
            {producto?.ventaGranel && <option value={GRANEL}>Granel por unidad base</option>}
            {(presentaciones.datos ?? [])
              .filter((p) => p.activo && p.habilitadaVenta)
              .map((presentacion) => (
                <option key={presentacion.idPresentacion} value={presentacion.idPresentacion}>
                  {presentacion.sku} · {presentacion.nombre}
                </option>
              ))}
          </select>
        </Campo>
        <Campo
          etiqueta="Cantidad"
          id="re-cantidad"
          ayuda={
            modalidad === GRANEL
              ? 'Respeta el mínimo y el incremento del producto; una cantidad fuera se rechaza.'
              : 'Una presentación se vende por unidades enteras.'
          }
        >
          <input
            id="re-cantidad"
            type="number"
            min="0"
            step={modalidad === GRANEL ? '0.001' : '1'}
            value={cantidad}
            onChange={(e) => setCantidad(e.target.value)}
            required
          />
        </Campo>
      </div>

      <Mensaje error={encontrados.error || presentaciones.error} />

      <div className="acciones-formulario">
        <button type="submit" disabled={enviando || !idProducto || !modalidad}>
          Agregar
        </button>
      </div>
    </form>
  )
}

function Renglones({ pedido, esBorrador, enviando, operar }) {
  const columnas = [
    {
      clave: 'producto',
      titulo: 'Producto',
      render: (f) => (
        <>
          {f.nombreProducto ?? `Producto ${f.idProducto}`}
          {f.codigoProducto && <div className="ayuda">{f.codigoProducto}</div>}
        </>
      ),
    },
    {
      clave: 'modalidad',
      titulo: 'Modalidad',
      render: (f) =>
        f.idPresentacion === null ? (
          <span className="etiqueta">granel</span>
        ) : (
          f.nombrePresentacion ?? `Presentación ${f.idPresentacion}`
        ),
    },
    {
      clave: 'cantidad',
      titulo: 'Cantidad',
      render: (f) => `${formatearCantidad(f.cantidad)}${f.unidad ? ` ${f.unidad}` : ''}`,
    },
    { clave: 'precio', titulo: 'Precio', render: (f) => formatearImporte(f.precioUnitario) },
    { clave: 'subtotal', titulo: 'Subtotal', render: (f) => formatearImporte(f.subtotal) },
    {
      clave: 'origen',
      titulo: 'Origen',
      render: (f) =>
        f.origenPrecio ? (
          <span className={f.origenPrecio === 'Sucursal' ? 'etiqueta etiqueta-activo' : 'etiqueta'}>
            {ETIQUETAS_ORIGEN_PRECIO[f.origenPrecio]}
          </span>
        ) : (
          '—'
        ),
    },
  ]

  if (esBorrador) {
    columnas.push({
      clave: 'acciones',
      titulo: 'Acciones',
      render: (f) => (
        <button
          type="button"
          className="quiet-action"
          disabled={enviando}
          onClick={() =>
            operar(() => pedidos.quitarRenglon(pedido.idPedido, f.idRenglon), 'Renglón quitado.')
          }
        >
          Quitar
        </button>
      ),
    })
  }

  const conProblema = pedido.renglones.filter((renglon) => renglon.problema)

  return (
    <>
      <h3>Renglones</h3>

      {conProblema.length > 0 && (
        <div className="formulario-panel">
          <p className="form-error" role="alert">
            Estos renglones dejaron de poder cotizarse y hay que resolverlos antes de confirmar:
          </p>
          <ul className="ayuda">
            {conProblema.map((renglon) => (
              <li key={renglon.idRenglon}>
                {renglon.nombreProducto ?? `Producto ${renglon.idProducto}`}: {renglon.problema}
              </li>
            ))}
          </ul>
        </div>
      )}

      <Tabla
        columnas={columnas}
        filas={pedido.renglones}
        clave={(f) => f.idRenglon}
        vacio="El pedido todavía no tiene renglones."
      />
    </>
  )
}

/**
 * La confirmación manda el total que está en pantalla. Si el servidor recalcula
 * otro, responde que cambió y hace falta confirmar de nuevo: ese número se usa
 * para comparar, nunca para cobrar.
 */
function PanelConfirmacion({ pedido, enviando, operar }) {
  const bloqueado =
    pedido.renglones.length === 0 || pedido.tieneProblemas || !pedido.idDomicilioEntrega

  return (
    <div className="formulario-panel">
      <h3>Confirmar</h3>
      <div className="tarjetas">
        <div className="tarjeta">
          <span className="eyebrow">Total</span>
          <strong style={{ fontSize: '1.4em' }}>{formatearImporte(pedido.total)}</strong>
          <span className="ayuda">
            Recalculado por el servidor cada vez que se abre el borrador.
          </span>
        </div>
      </div>

      {bloqueado && (
        <p className="ayuda">
          {pedido.renglones.length === 0
            ? 'Agregá al menos un renglón.'
            : pedido.tieneProblemas
              ? 'Hay renglones que dejaron de poder cotizarse.'
              : 'Elegí un domicilio de entrega.'}
        </p>
      )}

      <div className="acciones-formulario">
        <button
          type="button"
          disabled={enviando || bloqueado}
          onClick={() =>
            operar(
              () => pedidos.confirmar(pedido.idPedido, pedido.total),
              'Pedido confirmado y numerado.',
            )
          }
        >
          Confirmar pedido
        </button>
      </div>
    </div>
  )
}
