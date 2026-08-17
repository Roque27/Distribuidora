import { useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { clientes, formatearDomicilio } from '../clientesClient.js'
import {
  CANCELADOS,
  claseEstado,
  ESTADOS_PEDIDO,
  ETIQUETAS_CANAL,
  ETIQUETAS_ORIGEN_PRECIO,
  formatearCantidad,
  formatearFecha,
  formatearImporte,
  pedidos,
  SIN_RESERVAS,
} from '../pedidosClient.js'
import { logistica } from '../logisticaClient.js'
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
  const estaCancelado = CANCELADOS.has(pedido.estado)

  // Sin reservas la cancelación es la de US016 y no toca inventario. Con la
  // mercadería ya comprometida hay que liberar, y eso es otra operación: usar la
  // primera dejaría reservas activas sobre un pedido que ya no existe.
  const sinReservas = SIN_RESERVAS.has(pedido.estado)
  const sePuedeCancelar = !estaCancelado && pedido.estado !== 'DESPACHADO'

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
        {sePuedeCancelar && (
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

      {pedido.estado === 'AJUSTE_PENDIENTE' && (
        <PropuestaVigente idPedido={pedido.idPedido} pedido={pedido} />
      )}

      {estaCancelado && (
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
              () =>
                sinReservas
                  ? pedidos.cancelar(pedido.idPedido, motivo)
                  : logistica.cancelar(pedido.idPedido, motivo),
              sinReservas
                ? 'Pedido cancelado.'
                : 'Pedido cancelado. Las reservas quedaron liberadas.',
            )

            if (cancelado) {
              setCancelando(false)
              setMotivo('')
            }
          }}
        >
          <h3>Cancelar el pedido</h3>
          <p className="ayuda">
            {!pedido.numero
              ? 'El borrador nunca consumió número.'
              : sinReservas
                ? `${pedido.numero} conserva su número y su historia. El inventario no se toca porque el pedido nunca lo movió.`
                : `${pedido.numero} tiene mercadería reservada. Cancelarlo la libera y vuelve a quedar disponible; la existencia física no cambia, porque liberar es dejar de prometer y no devolver.`}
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

/**
 * La propuesta abierta sobre el pedido, en la ficha de administración.
 *
 * Es solo lectura a propósito: la responde quien creó el pedido -- y en un
 * pedido del portal, la cuenta del comercio. Administración la emite y la ve; si
 * también pudiera aceptarla, la conformidad del cliente dejaría de existir.
 */
function PropuestaVigente({ idPedido, pedido }) {
  const recurso = useRecurso(() => logistica.obtenerPropuesta(idPedido), [idPedido])

  if (recurso.cargando || !recurso.datos) {
    return null
  }

  const propuesta = recurso.datos
  const vencida = new Date(propuesta.venceEn) <= new Date()
  const porRenglon = new Map(pedido.renglones.map((renglon) => [renglon.idRenglon, renglon]))
  const total = propuesta.renglones.reduce(
    (suma, renglon) => suma + renglon.cantidadPropuesta * renglon.precioUnitario,
    0,
  )

  return (
    <div className="formulario-panel">
      <h3>
        Propuesta {propuesta.version > 1 ? `${propuesta.version} ` : ''}esperando respuesta
      </h3>
      <p className="ayuda">
        {vencida
          ? 'Venció y ya no se puede aceptar. Se le puede emitir otra desde la bandeja de logística.'
          : `Vence el ${formatearFecha(propuesta.venceEn)}. La responde quien creó el pedido.`}
      </p>
      {propuesta.motivo && <p className="ayuda">{propuesta.motivo}</p>}

      <Tabla
        columnas={[
          {
            clave: 'producto',
            titulo: 'Producto',
            render: (f) =>
              porRenglon.get(f.idRenglon)?.nombreProducto ?? `Renglón ${f.idRenglon}`,
          },
          {
            clave: 'pedida',
            titulo: 'Pedida',
            render: (f) => formatearCantidad(f.cantidadSolicitada),
          },
          {
            clave: 'propuesta',
            titulo: 'Ofrecida',
            render: (f) => formatearCantidad(f.cantidadPropuesta),
          },
          {
            clave: 'precio',
            titulo: 'Precio',
            render: (f) => formatearImporte(f.precioUnitario),
          },
          {
            clave: 'subtotal',
            titulo: 'Subtotal',
            render: (f) => formatearImporte(f.cantidadPropuesta * f.precioUnitario),
          },
        ]}
        filas={propuesta.renglones}
        clave={(f) => f.idRenglon}
        vacio="La propuesta no tiene renglones."
      />

      {/* El precio no se recalcula: reducir por falta de stock no es renegociar. */}
      <p className="ayuda">
        Total si el cliente acepta: {formatearImporte(total)} · hoy el pedido dice{' '}
        {formatearImporte(pedido.total)}.
      </p>
    </div>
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
/**
 * Alta de renglón desde el catálogo cotizable.
 *
 * Ofrece únicamente lo que ese comercio puede comprar en esa sucursal: con
 * precio vigente, dentro del surtido y con la modalidad habilitada. El catálogo
 * de productos mostraba además lo que no se podía pedir, y el usuario se enteraba
 * al fallar el alta.
 */
function AltaRenglon({ pedido, enviando, operar }) {
  const [busqueda, setBusqueda] = useState('')
  const [seleccion, setSeleccion] = useState('')
  const [cantidad, setCantidad] = useState('1')

  const encontrados = useRecurso(
    () =>
      pedidos.catalogo({
        idCliente: pedido.idCliente,
        idSucursal: pedido.idSucursal,
        texto: busqueda,
        tamano: 25,
      }),
    [pedido.idCliente, pedido.idSucursal, busqueda],
  )

  // Producto y modalidad viajan juntos en el valor del select: elegir "pack x6"
  // ya dice de qué producto es, y separarlos obligaría a encadenar dos consultas
  // para volver a saberlo.
  const opciones = (encontrados.datos?.productos ?? []).flatMap((producto) =>
    producto.modalidades.map((modalidad) => ({
      clave: `${producto.idProducto}:${modalidad.idPresentacion ?? GRANEL}`,
      idProducto: producto.idProducto,
      idPresentacion: modalidad.idPresentacion,
      esGranel: modalidad.esGranel,
      cantidadMinima: modalidad.cantidadMinima,
      incremento: modalidad.incremento,
      hayStock: modalidad.hayStock,
      precio: modalidad.precio,
      etiqueta: modalidad.esGranel
        ? `${producto.codigo} · ${producto.nombre} · granel por ${modalidad.unidad?.toLowerCase() ?? 'unidad base'}`
        : `${producto.codigo} · ${producto.nombre} · ${modalidad.nombre}`,
    })),
  )

  const elegida = opciones.find((opcion) => opcion.clave === seleccion)

  return (
    <form
      className="formulario-panel"
      onSubmit={async (evento) => {
        evento.preventDefault()
        const agregado = await operar(
          () =>
            pedidos.guardarRenglon(pedido.idPedido, {
              idProducto: elegida.idProducto,
              idPresentacion: elegida.idPresentacion,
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
        <Campo
          etiqueta="Modalidad"
          id="re-modalidad"
          ayuda="Cada modalidad tiene su precio: no se deduce de otra."
        >
          <select
            id="re-modalidad"
            value={seleccion}
            onChange={(e) => setSeleccion(e.target.value)}
            disabled={encontrados.cargando}
            required
          >
            <option value="">Elegir</option>
            {opciones.map((opcion) => (
              <option key={opcion.clave} value={opcion.clave}>
                {opcion.etiqueta} · {formatearImporte(opcion.precio)}
                {opcion.hayStock ? '' : ' · sin stock'}
              </option>
            ))}
          </select>
        </Campo>
        <Campo
          etiqueta="Cantidad"
          id="re-cantidad"
          ayuda={
            elegida?.esGranel
              ? 'Respeta el mínimo y el incremento del producto; una cantidad fuera se rechaza.'
              : 'Una presentación se vende por unidades enteras.'
          }
        >
          <input
            id="re-cantidad"
            type="number"
            min={elegida?.esGranel ? (elegida.cantidadMinima ?? 0) : 1}
            step={elegida?.esGranel ? (elegida.incremento ?? 0.001) : 1}
            value={cantidad}
            onChange={(e) => setCantidad(e.target.value)}
            required
          />
        </Campo>
      </div>

      {/*
        Sin stock no impide pedir: la señal informa, y reservar es US017. Se
        muestra para que quien toma el pedido pueda avisarlo en el momento.
      */}
      {elegida && !elegida.hayStock && (
        <p className="ayuda">
          No hay stock de esta modalidad en la sucursal. El pedido se puede cargar igual.
        </p>
      )}

      <Mensaje error={encontrados.error} />

      <div className="acciones-formulario">
        <button type="submit" disabled={enviando || !elegida}>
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
