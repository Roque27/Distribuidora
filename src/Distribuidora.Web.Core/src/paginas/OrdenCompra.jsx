import { useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { compras, ESTADOS_ORDEN, formatearImporte } from '../comprasClient.js'
import { organizacion } from '../inventarioClient.js'
import { Campo, Cargando, Confirmacion, Mensaje, Tabla } from '../components/Ui.jsx'
import { useRecurso } from '../hooks/useRecurso.js'
import { useSesion } from '../sesion.js'

export default function OrdenCompra() {
  const { idOrden } = useParams()
  const { puedeAdministrar } = useSesion()

  const orden = useRecurso(() => compras.ordenes.obtener(idOrden), [idOrden])
  const recepciones = useRecurso(() => compras.ordenes.recepciones(idOrden), [idOrden])
  const depositos = useRecurso(() => organizacion.depositos())

  const [recibiendo, setRecibiendo] = useState(false)
  const [remito, setRemito] = useState({ idDeposito: '', numeroRemito: '', fechaRemito: '', observacion: '' })
  const [cantidades, setCantidades] = useState({})
  const [confirmacion, setConfirmacion] = useState(null)
  const [mensaje, setMensaje] = useState('')
  const [advertencia, setAdvertencia] = useState('')
  const [error, setError] = useState('')
  const [enviando, setEnviando] = useState(false)

  function recargar() {
    orden.recargar()
    recepciones.recargar()
  }

  function iniciarRecepcion() {
    const inicial = {}
    for (const renglon of orden.datos.renglones) {
      inicial[renglon.idRenglon] = {
        cantidadRecibida: String(Number(renglon.cantidad) - Number(renglon.cantidadRecibida)),
        cantidadRechazada: '0',
        costoUnitarioReal: '',
        motivoDiferencia: '',
      }
    }

    setCantidades(inicial)
    setRemito({ idDeposito: '', numeroRemito: '', fechaRemito: '', observacion: '' })
    setRecibiendo(true)
  }

  async function confirmarRecepcion(evento) {
    evento.preventDefault()
    setEnviando(true)
    setError('')
    setMensaje('')
    setAdvertencia('')

    const renglones = orden.datos.renglones
      .map((renglon) => ({ renglon, datos: cantidades[renglon.idRenglon] }))
      .filter(({ datos }) => Number(datos?.cantidadRecibida ?? 0) > 0)
      .map(({ renglon, datos }) => ({
        idOrdenRenglon: renglon.idRenglon,
        idProducto: renglon.idProducto,
        idPresentacion: renglon.idPresentacion,
        cantidadRecibida: Number(datos.cantidadRecibida),
        cantidadRechazada: Number(datos.cantidadRechazada || 0),
        costoUnitarioReal: datos.costoUnitarioReal === '' ? null : Number(datos.costoUnitarioReal),
        motivoDiferencia: datos.motivoDiferencia || null,
      }))

    try {
      const resultado = await compras.recepciones.confirmar({
        idOrden: Number(idOrden),
        idDeposito: Number(remito.idDeposito),
        numeroRemito: remito.numeroRemito || null,
        fechaRemito: remito.fechaRemito || null,
        esDirecta: false,
        observacion: remito.observacion || null,
        renglones,
      })

      setMensaje(`Recepción ${resultado.recepcion.numero} confirmada. El ingreso de inventario ya está aplicado.`)
      if (resultado.remitosPrevios.length > 0) {
        setAdvertencia(
          `Este proveedor ya tiene ${resultado.remitosPrevios.length} recepción(es) con el mismo número de remito. Verificá que no sea un duplicado.`,
        )
      }

      setRecibiendo(false)
      recargar()
    } catch (fallo) {
      setError(fallo.message)
    } finally {
      setEnviando(false)
    }
  }

  async function ejecutarTransicion() {
    const accion = confirmacion
    setConfirmacion(null)
    setEnviando(true)
    setError('')
    setMensaje('')

    try {
      if (accion === 'emitir') {
        await compras.ordenes.emitir(idOrden)
        setMensaje('Orden emitida. Quedó la instantánea de productos, presentaciones, conversiones y costos.')
      } else {
        await compras.ordenes.cancelar(idOrden)
        setMensaje('Orden cancelada. Lo ya recibido y sus movimientos se conservan.')
      }

      recargar()
    } catch (fallo) {
      setError(fallo.message)
    } finally {
      setEnviando(false)
    }
  }

  if (orden.cargando) {
    return <Cargando />
  }

  if (orden.error) {
    return (
      <section>
        <Mensaje error={orden.error} />
        <Link to="/compras/ordenes">Volver a órdenes</Link>
      </section>
    )
  }

  const datos = orden.datos
  const admiteRecepcion = datos.estado === 'EMITIDA' || datos.estado === 'RECIBIDA_PARCIAL'
  const admiteCancelacion = datos.estado !== 'RECIBIDA' && datos.estado !== 'CANCELADA'
  const depositosDeLaOrden = (depositos.datos ?? []).filter(
    (d) => d.activo && d.idSucursal === datos.idSucursal,
  )

  return (
    <section>
      <header className="pagina-encabezado">
        <div>
          <p className="eyebrow">
            <Link to="/compras/ordenes">Órdenes de compra</Link> · {datos.razonSocialProveedor}
          </p>
          <h2>{datos.numero}</h2>
          <p className="role">
            <span className="etiqueta">{ESTADOS_ORDEN[datos.estado] ?? datos.estado}</span> · total{' '}
            {formatearImporte(datos.total)}
          </p>
        </div>
        {puedeAdministrar && (
          <div className="acciones-fila">
            {datos.estado === 'BORRADOR' && (
              <button type="button" onClick={() => setConfirmacion('emitir')} disabled={enviando}>
                Emitir
              </button>
            )}
            {admiteRecepcion && (
              <button type="button" onClick={iniciarRecepcion} disabled={enviando}>
                Registrar recepción
              </button>
            )}
            {admiteCancelacion && (
              <button type="button" className="quiet-action" onClick={() => setConfirmacion('cancelar')} disabled={enviando}>
                Cancelar
              </button>
            )}
          </div>
        )}
      </header>

      <Mensaje error={error || recepciones.error} exito={mensaje} />
      {advertencia && <p className="form-error" role="status">{advertencia}</p>}

      <h3>Renglones</h3>
      <Tabla
        columnas={[
          {
            clave: 'producto',
            titulo: 'Producto',
            render: (f) => f.nombreProducto ?? `#${f.idProducto}`,
          },
          {
            clave: 'presentacion',
            titulo: 'Presentación',
            render: (f) =>
              f.nombrePresentacion
                ? `${f.nombrePresentacion} (× ${Number(f.factorAplicado ?? 0)})`
                : `#${f.idPresentacion}`,
          },
          { clave: 'solicitado', titulo: 'Solicitado', render: (f) => Number(f.cantidad) },
          { clave: 'recibido', titulo: 'Recibido', render: (f) => Number(f.cantidadRecibida) },
          {
            clave: 'pendiente',
            titulo: 'Pendiente',
            render: (f) => <strong>{Number(f.cantidad) - Number(f.cantidadRecibida)}</strong>,
          },
          { clave: 'costo', titulo: 'Costo unitario', render: (f) => formatearImporte(f.costoUnitario) },
          { clave: 'subtotal', titulo: 'Subtotal', render: (f) => formatearImporte(f.subtotal) },
        ]}
        filas={datos.renglones}
        clave={(f) => f.idRenglon}
        vacio="La orden no tiene renglones."
      />

      {recibiendo && (
        <form className="formulario-panel" onSubmit={confirmarRecepcion}>
          <h3>Registrar recepción</h3>
          <p className="ayuda">
            Se informa por renglón lo efectivamente recibido. La confirmación es atómica: o entran
            todos los renglones o no entra ninguno. Recibir más que lo pendiente se rechaza; el
            excedente se carga aparte como recepción directa vinculada.
          </p>

          <div className="formulario-grilla">
            <Campo etiqueta="Depósito receptor" id="rec-deposito" ayuda="Solo depósitos de la sucursal de la orden.">
              <select id="rec-deposito" value={remito.idDeposito} onChange={(e) => setRemito({ ...remito, idDeposito: e.target.value })} required>
                <option value="">Elegir</option>
                {depositosDeLaOrden.map((d) => (
                  <option key={d.idDeposito} value={d.idDeposito}>{d.nombre}</option>
                ))}
              </select>
            </Campo>
            <Campo etiqueta="Número de remito" id="rec-remito">
              <input id="rec-remito" maxLength={50} value={remito.numeroRemito} onChange={(e) => setRemito({ ...remito, numeroRemito: e.target.value })} />
            </Campo>
            <Campo etiqueta="Fecha del remito" id="rec-fecha">
              <input id="rec-fecha" type="date" value={remito.fechaRemito} onChange={(e) => setRemito({ ...remito, fechaRemito: e.target.value })} />
            </Campo>
            <Campo etiqueta="Observación" id="rec-observacion">
              <input id="rec-observacion" maxLength={400} value={remito.observacion} onChange={(e) => setRemito({ ...remito, observacion: e.target.value })} />
            </Campo>
          </div>

          {datos.renglones.map((renglon) => {
            const pendiente = Number(renglon.cantidad) - Number(renglon.cantidadRecibida)
            const valores = cantidades[renglon.idRenglon] ?? {}

            return (
              <div className="formulario-grilla" key={renglon.idRenglon}>
                <Campo etiqueta={renglon.nombreProducto ?? `Producto #${renglon.idProducto}`} id={`rec-cant-${renglon.idRenglon}`} ayuda={`Pendiente: ${pendiente}`}>
                  <input
                    id={`rec-cant-${renglon.idRenglon}`}
                    type="number"
                    step="1"
                    min="0"
                    max={pendiente}
                    value={valores.cantidadRecibida ?? ''}
                    onChange={(e) =>
                      setCantidades({
                        ...cantidades,
                        [renglon.idRenglon]: { ...valores, cantidadRecibida: e.target.value },
                      })
                    }
                  />
                </Campo>
                <Campo etiqueta="Rechazado" id={`rec-rech-${renglon.idRenglon}`} ayuda="Queda registrado y no aumenta el inventario.">
                  <input
                    id={`rec-rech-${renglon.idRenglon}`}
                    type="number"
                    step="1"
                    min="0"
                    value={valores.cantidadRechazada ?? '0'}
                    onChange={(e) =>
                      setCantidades({
                        ...cantidades,
                        [renglon.idRenglon]: { ...valores, cantidadRechazada: e.target.value },
                      })
                    }
                  />
                </Campo>
                <Campo etiqueta="Costo real" id={`rec-costo-${renglon.idRenglon}`} ayuda={`Ordenado: ${formatearImporte(renglon.costoUnitario)}. Exige motivo y autorización.`}>
                  <input
                    id={`rec-costo-${renglon.idRenglon}`}
                    type="number"
                    step="0.01"
                    min="0"
                    value={valores.costoUnitarioReal ?? ''}
                    onChange={(e) =>
                      setCantidades({
                        ...cantidades,
                        [renglon.idRenglon]: { ...valores, costoUnitarioReal: e.target.value },
                      })
                    }
                  />
                </Campo>
                <Campo etiqueta="Motivo de la diferencia" id={`rec-motivo-${renglon.idRenglon}`}>
                  <input
                    id={`rec-motivo-${renglon.idRenglon}`}
                    maxLength={300}
                    value={valores.motivoDiferencia ?? ''}
                    onChange={(e) =>
                      setCantidades({
                        ...cantidades,
                        [renglon.idRenglon]: { ...valores, motivoDiferencia: e.target.value },
                      })
                    }
                  />
                </Campo>
              </div>
            )
          })}

          <div className="acciones-formulario">
            <button type="submit" disabled={enviando}>Confirmar recepción</button>
            <button type="button" className="quiet-action" onClick={() => setRecibiendo(false)}>Cancelar</button>
          </div>
        </form>
      )}

      <h3>Recepciones</h3>
      {recepciones.cargando ? (
        <Cargando />
      ) : (
        (recepciones.datos ?? []).map((recepcion) => (
          <article key={recepcion.idRecepcion} className="formulario-panel">
            <h4>
              {recepcion.numero} · {new Date(recepcion.fechaConfirmacion).toLocaleString()}
              {recepcion.numeroRemito ? ` · remito ${recepcion.numeroRemito}` : ''}
            </h4>
            <Tabla
              columnas={[
                { clave: 'producto', titulo: 'Producto', render: (f) => f.idProducto },
                { clave: 'recibido', titulo: 'Recibido', render: (f) => Number(f.cantidadRecibida) },
                { clave: 'rechazado', titulo: 'Rechazado', render: (f) => Number(f.cantidadRechazada) },
                {
                  clave: 'costo',
                  titulo: 'Costo real',
                  render: (f) => (f.costoUnitarioReal === null ? '—' : formatearImporte(f.costoUnitarioReal)),
                },
                { clave: 'motivo', titulo: 'Motivo', render: (f) => f.motivoDiferencia ?? '—' },
                {
                  clave: 'movimiento',
                  titulo: 'Movimiento',
                  render: (f) =>
                    f.idMovimiento === null ? (
                      '—'
                    ) : (
                      <Link to={`/inventario/${f.idProducto}/${recepcion.idDeposito}`}>#{f.idMovimiento}</Link>
                    ),
                },
              ]}
              filas={recepcion.renglones}
              clave={(f) => f.idRenglonRecepcion}
            />
          </article>
        ))
      )}
      {!recepciones.cargando && (recepciones.datos ?? []).length === 0 && (
        <p className="status">Todavía no hay recepciones confirmadas para esta orden.</p>
      )}

      <Confirmacion
        abierto={confirmacion !== null}
        titulo={confirmacion === 'emitir' ? 'Emitir la orden' : 'Cancelar la orden'}
        detalle={
          confirmacion === 'emitir'
            ? 'Queda emitida con su instantánea y ya no admite cambios de cantidades ni importes.'
            : 'El saldo pendiente no se recibirá. Las recepciones ya confirmadas y sus movimientos se conservan.'
        }
        onConfirmar={ejecutarTransicion}
        onCancelar={() => setConfirmacion(null)}
      />
    </section>
  )
}
