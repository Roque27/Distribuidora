import { useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { catalogo } from '../catalogoClient.js'
import { ETIQUETAS_MOVIMIENTO, inventario, organizacion } from '../inventarioClient.js'
import { Campo, Cargando, Mensaje, Tabla } from '../components/Ui.jsx'
import { useRecurso } from '../hooks/useRecurso.js'
import { useSesion } from '../sesion.js'

const OPERACIONES = [
  { valor: 'INGRESO', titulo: 'Ingreso' },
  { valor: 'EGRESO', titulo: 'Egreso' },
  { valor: 'AJUSTE', titulo: 'Ajuste por conteo' },
  { valor: 'TRANSFERENCIA', titulo: 'Transferencia' },
]

export default function MovimientoProducto() {
  const { idProducto, idDeposito } = useParams()
  const { puedeAdministrar } = useSesion()

  const producto = useRecurso(() => catalogo.productos.obtener(idProducto), [idProducto])
  const presentaciones = useRecurso(() => catalogo.productos.presentaciones(idProducto), [idProducto])
  const depositos = useRecurso(() => organizacion.depositos())
  const motivos = useRecurso(() => organizacion.motivosAjuste())
  const composicion = useRecurso(
    () => inventario.composicion(idProducto, idDeposito),
    [idProducto, idDeposito],
  )
  const movimientos = useRecurso(
    () => inventario.movimientos({ idProducto, idDeposito, limite: 100 }),
    [idProducto, idDeposito],
  )

  const [operacion, setOperacion] = useState(null)
  const [formulario, setFormulario] = useState({
    cantidad: '',
    idPresentacion: '',
    idMotivoAjuste: '',
    idDepositoDestino: '',
    observacion: '',
  })
  const [mensaje, setMensaje] = useState('')
  const [error, setError] = useState('')
  const [enviando, setEnviando] = useState(false)

  function recargarTodo() {
    composicion.recargar()
    movimientos.recargar()
  }

  async function confirmar(evento) {
    evento.preventDefault()
    setEnviando(true)
    setError('')
    setMensaje('')

    const base = {
      idProducto: Number(idProducto),
      idDeposito: Number(idDeposito),
      cantidad: Number(formulario.cantidad),
      idPresentacion: formulario.idPresentacion === '' ? null : Number(formulario.idPresentacion),
      observacion: formulario.observacion === '' ? null : formulario.observacion,
    }

    try {
      if (operacion === 'INGRESO') {
        await inventario.ingresar(base)
        setMensaje('Ingreso registrado.')
      } else if (operacion === 'EGRESO') {
        await inventario.egresar(base)
        setMensaje('Egreso registrado.')
      } else if (operacion === 'AJUSTE') {
        await inventario.ajustar({ ...base, idMotivoAjuste: Number(formulario.idMotivoAjuste) })
        setMensaje('Ajuste registrado por la diferencia contra el saldo teórico.')
      } else {
        await inventario.transferir({ ...base, idDepositoDestino: Number(formulario.idDepositoDestino) })
        setMensaje('Transferencia registrada.')
      }

      setOperacion(null)
      setFormulario({ cantidad: '', idPresentacion: '', idMotivoAjuste: '', idDepositoDestino: '', observacion: '' })
      recargarTodo()
    } catch (fallo) {
      setError(fallo.message)
    } finally {
      setEnviando(false)
    }
  }

  async function abrir(accion, datos, exito) {
    setEnviando(true)
    setError('')
    setMensaje('')

    try {
      await accion(datos)
      setMensaje(exito)
      recargarTodo()
    } catch (fallo) {
      setError(fallo.message)
    } finally {
      setEnviando(false)
    }
  }

  if (producto.cargando || composicion.cargando) {
    return <Cargando />
  }

  if (producto.error) {
    return (
      <section>
        <Mensaje error={producto.error} />
        <Link to="/inventario/existencias">Volver a existencias</Link>
      </section>
    )
  }

  const datos = producto.datos
  const comp = composicion.datos
  const depositoActual = (depositos.datos ?? []).find((d) => String(d.idDeposito) === String(idDeposito))
  const esAjuste = operacion === 'AJUSTE'
  const esTransferencia = operacion === 'TRANSFERENCIA'

  return (
    <section>
      <header className="pagina-encabezado">
        <div>
          <p className="eyebrow">
            <Link to="/inventario/existencias">Existencias</Link> · {depositoActual?.nombre ?? 'Depósito'}
          </p>
          <h2>{datos.nombre}</h2>
          <p className="role">
            <code>{datos.codigo}</code> · {datos.tipoFisico.replace('_', ' ').toLowerCase()}
          </p>
        </div>
        {puedeAdministrar && (
          <div className="acciones-fila">
            {OPERACIONES.map((op) => (
              <button
                key={op.valor}
                type="button"
                className={operacion === op.valor ? '' : 'quiet-action'}
                onClick={() => setOperacion(operacion === op.valor ? null : op.valor)}
              >
                {op.titulo}
              </button>
            ))}
          </div>
        )}
      </header>

      <Mensaje error={error || movimientos.error} exito={mensaje} />

      <div className="tarjetas">
        <article className="tarjeta">
          <p className="eyebrow">Existencia</p>
          <strong className="tarjeta-numero">{Number(comp?.cantidadBase ?? 0)}</strong>
        </article>
        {comp && comp.tipoFisico !== 'SIMPLE' && (
          <article className="tarjeta">
            <p className="eyebrow">Composición física</p>
            <strong className="tarjeta-numero">{Number(comp.cantidadCompuesta)}</strong>
            <span className={comp.concilia ? 'etiqueta etiqueta-activo' : 'etiqueta etiqueta-inactivo'}>
              {comp.concilia ? 'concilia' : 'no concilia'}
            </span>
          </article>
        )}
      </div>

      {operacion && (
        <form className="formulario-panel" onSubmit={confirmar}>
          <h3>{OPERACIONES.find((o) => o.valor === operacion)?.titulo}</h3>
          {esAjuste && (
            <p className="ayuda">
              Se informa el stock contado. El sistema registra un movimiento por la diferencia
              contra el saldo teórico; si coinciden, no genera nada.
            </p>
          )}

          <div className="formulario-grilla">
            <Campo etiqueta={esAjuste ? 'Stock contado' : 'Cantidad'} id="mov-cantidad">
              <input id="mov-cantidad" type="number" step="0.001" min="0" value={formulario.cantidad} onChange={(e) => setFormulario({ ...formulario, cantidad: e.target.value })} required />
            </Campo>

            {!esAjuste && (
              <Campo etiqueta="Presentación" id="mov-presentacion" ayuda="Sin presentación, la cantidad va en unidad base.">
                <select id="mov-presentacion" value={formulario.idPresentacion} onChange={(e) => setFormulario({ ...formulario, idPresentacion: e.target.value })}>
                  <option value="">Unidad base</option>
                  {(presentaciones.datos ?? []).filter((p) => p.activo).map((p) => (
                    <option key={p.idPresentacion} value={p.idPresentacion}>
                      {p.nombre} ({Number(p.factorBase)})
                    </option>
                  ))}
                </select>
              </Campo>
            )}

            {esAjuste && (
              <Campo etiqueta="Motivo" id="mov-motivo">
                <select id="mov-motivo" value={formulario.idMotivoAjuste} onChange={(e) => setFormulario({ ...formulario, idMotivoAjuste: e.target.value })} required>
                  <option value="">Elegir</option>
                  {(motivos.datos ?? []).filter((m) => m.activo).map((m) => (
                    <option key={m.idMotivo} value={m.idMotivo}>{m.nombre}</option>
                  ))}
                </select>
              </Campo>
            )}

            {esTransferencia && (
              <Campo etiqueta="Depósito de destino" id="mov-destino" ayuda="Solo depósitos de la misma sucursal.">
                <select id="mov-destino" value={formulario.idDepositoDestino} onChange={(e) => setFormulario({ ...formulario, idDepositoDestino: e.target.value })} required>
                  <option value="">Elegir</option>
                  {(depositos.datos ?? [])
                    .filter((d) => d.activo && d.idSucursal === depositoActual?.idSucursal && String(d.idDeposito) !== String(idDeposito))
                    .map((d) => (
                      <option key={d.idDeposito} value={d.idDeposito}>{d.nombre}</option>
                    ))}
                </select>
              </Campo>
            )}

            <Campo etiqueta="Observación" id="mov-observacion">
              <input id="mov-observacion" value={formulario.observacion} onChange={(e) => setFormulario({ ...formulario, observacion: e.target.value })} maxLength={500} />
            </Campo>
          </div>

          <div className="acciones-formulario">
            <button type="submit" disabled={enviando}>Confirmar</button>
            <button type="button" className="quiet-action" onClick={() => setOperacion(null)}>Cancelar</button>
          </div>
        </form>
      )}

      {comp && comp.empaques.length > 0 && (
        <>
          <h3>Empaques</h3>
          <Tabla
            columnas={[
              { clave: 'nombre', titulo: 'Presentación', render: (f) => f.nombrePresentacion },
              { clave: 'estado', titulo: 'Estado', render: (f) => <span className="etiqueta">{f.estado.toLowerCase()}</span> },
              { clave: 'cantidad', titulo: 'Cantidad', render: (f) => Number(f.cantidad) },
              { clave: 'equivale', titulo: 'Equivale a', render: (f) => Number(f.cantidad) * Number(f.factorBase) },
              {
                clave: 'acciones',
                titulo: 'Acciones',
                render: (f) =>
                  puedeAdministrar && f.estado === 'CERRADO' && Number(f.cantidad) > 0 ? (
                    <button
                      type="button"
                      className="quiet-action"
                      disabled={enviando}
                      onClick={() =>
                        abrir(
                          inventario.abrirEmpaque,
                          {
                            idProducto: Number(idProducto),
                            idDeposito: Number(idDeposito),
                            idPresentacion: f.idPresentacion,
                            cantidad: 1,
                          },
                          'Empaque abierto. La cantidad base no cambió.',
                        )
                      }
                    >
                      Abrir uno
                    </button>
                  ) : null,
              },
            ]}
            filas={comp.empaques}
            clave={(f) => `${f.idPresentacion}-${f.estado}`}
          />
        </>
      )}

      {comp && comp.contenedores.length > 0 && (
        <>
          <h3>Contenedores</h3>
          <p className="ayuda">Cada contenedor conserva su propio remanente. Pueden coexistir varios abiertos.</p>
          <Tabla
            columnas={[
              { clave: 'sku', titulo: 'Contenedor', render: (f) => <code>{f.sku}</code> },
              { clave: 'contenido', titulo: 'Contenido inicial', render: (f) => Number(f.contenidoInicial) },
              { clave: 'remanente', titulo: 'Remanente', render: (f) => <strong>{Number(f.remanente)}</strong> },
              { clave: 'estado', titulo: 'Estado', render: (f) => <span className="etiqueta">{f.estado.toLowerCase()}</span> },
              {
                clave: 'acciones',
                titulo: 'Acciones',
                render: (f) =>
                  puedeAdministrar && f.estado === 'CERRADO' ? (
                    <button
                      type="button"
                      className="quiet-action"
                      disabled={enviando}
                      onClick={() =>
                        abrir(
                          inventario.abrirContenedor,
                          {
                            idProducto: Number(idProducto),
                            idDeposito: Number(idDeposito),
                            cantidad: 0,
                            idContenedor: f.idContenedor,
                          },
                          'Contenedor abierto.',
                        )
                      }
                    >
                      Abrir
                    </button>
                  ) : null,
              },
            ]}
            filas={comp.contenedores}
            clave={(f) => f.idContenedor}
          />
        </>
      )}

      <h3>Movimientos</h3>
      {movimientos.cargando ? (
        <Cargando />
      ) : (
        <Tabla
          columnas={[
            {
              clave: 'fecha',
              titulo: 'Fecha',
              render: (f) => new Date(f.fechaConfirmacion).toLocaleString(),
            },
            {
              clave: 'tipo',
              titulo: 'Tipo',
              render: (f) => ETIQUETAS_MOVIMIENTO[f.tipo] ?? f.tipo,
            },
            {
              clave: 'cantidad',
              titulo: 'Cantidad',
              render: (f) => Number(f.cantidadBase),
            },
            {
              clave: 'original',
              titulo: 'Informado',
              render: (f) =>
                f.cantidadOriginal
                  ? `${Number(f.cantidadOriginal)} × ${Number(f.factorAplicado)}`
                  : '—',
            },
            { clave: 'saldo', titulo: 'Saldo', render: (f) => <strong>{Number(f.saldoResultante)}</strong> },
            { clave: 'observacion', titulo: 'Observación', render: (f) => f.observacion ?? '—' },
          ]}
          filas={movimientos.datos ?? []}
          clave={(f) => f.idMovimiento}
          vacio="Sin movimientos registrados."
        />
      )}
    </section>
  )
}
