import { useState } from 'react'
import { Link } from 'react-router-dom'
import { catalogo } from '../catalogoClient.js'
import { compras, formatearImporte } from '../comprasClient.js'
import { organizacion } from '../inventarioClient.js'
import { Campo, Mensaje } from '../components/Ui.jsx'
import { useRecurso } from '../hooks/useRecurso.js'
import { useSesion } from '../sesion.js'

const RENGLON_VACIO = { idProducto: '', idPresentacion: '', cantidadRecibida: '', cantidadRechazada: '0', costoUnitarioReal: '' }

/**
 * Recepción sin orden previa. Es una excepción autorizada: exige proveedor,
 * depósito, documento, costos y motivo, y el servidor la rechaza si el usuario
 * no tiene la política de excepción.
 */
export default function RecepcionDirecta() {
  const { puedeAdministrar } = useSesion()

  const proveedores = useRecurso(() => compras.proveedores.listar({ soloActivos: true }))
  const depositos = useRecurso(() => organizacion.depositos())
  const productos = useRecurso(
    () => catalogo.productos.buscar({ estado: 'ACTIVO', comprable: true, tamano: 200 }),
    [],
  )

  const [cabecera, setCabecera] = useState({
    idProveedor: '',
    idDeposito: '',
    numeroRemito: '',
    fechaRemito: '',
    motivo: '',
    observacion: '',
  })
  const [renglones, setRenglones] = useState([{ ...RENGLON_VACIO }])
  const [mensaje, setMensaje] = useState('')
  const [advertencia, setAdvertencia] = useState('')
  const [error, setError] = useState('')
  const [enviando, setEnviando] = useState(false)

  function cambiarRenglon(indice, cambios) {
    setRenglones(renglones.map((renglon, i) => (i === indice ? { ...renglon, ...cambios } : renglon)))
  }

  async function confirmar(evento) {
    evento.preventDefault()
    setEnviando(true)
    setError('')
    setMensaje('')
    setAdvertencia('')

    try {
      const resultado = await compras.recepciones.confirmar({
        idProveedor: Number(cabecera.idProveedor),
        idDeposito: Number(cabecera.idDeposito),
        numeroRemito: cabecera.numeroRemito || null,
        fechaRemito: cabecera.fechaRemito || null,
        esDirecta: true,
        motivo: cabecera.motivo,
        observacion: cabecera.observacion || null,
        renglones: renglones.map((renglon) => ({
          idOrdenRenglon: null,
          idProducto: Number(renglon.idProducto),
          idPresentacion: Number(renglon.idPresentacion),
          cantidadRecibida: Number(renglon.cantidadRecibida),
          cantidadRechazada: Number(renglon.cantidadRechazada || 0),
          costoUnitarioReal: Number(renglon.costoUnitarioReal),
          motivoDiferencia: null,
        })),
      })

      setMensaje(`Recepción directa ${resultado.recepcion.numero} confirmada.`)
      if (resultado.remitosPrevios.length > 0) {
        setAdvertencia(
          `Este proveedor ya tiene ${resultado.remitosPrevios.length} recepción(es) con el mismo número de remito. Verificá que no sea un duplicado.`,
        )
      }

      setCabecera({ idProveedor: '', idDeposito: '', numeroRemito: '', fechaRemito: '', motivo: '', observacion: '' })
      setRenglones([{ ...RENGLON_VACIO }])
    } catch (fallo) {
      setError(fallo.message)
    } finally {
      setEnviando(false)
    }
  }

  return (
    <section>
      <header className="pagina-encabezado">
        <div>
          <p className="eyebrow">
            <Link to="/compras/ordenes">Compras</Link>
          </p>
          <h2>Recepción directa</h2>
          <p className="ayuda">
            Para mercadería que llegó sin una orden previa. Exige autorización de administración,
            motivo y costo por renglón. Un excedente sobre una orden se carga acá y queda vinculado a
            la recepción que complementa.
          </p>
        </div>
      </header>

      <Mensaje error={error} exito={mensaje} />
      {advertencia && <p className="form-error" role="status">{advertencia}</p>}

      {!puedeAdministrar ? (
        <p className="status">Esta operación requiere un perfil de administración.</p>
      ) : (
        <form className="formulario-panel" onSubmit={confirmar}>
          <div className="formulario-grilla">
            <Campo etiqueta="Proveedor" id="rd-proveedor">
              <select id="rd-proveedor" value={cabecera.idProveedor} onChange={(e) => setCabecera({ ...cabecera, idProveedor: e.target.value })} required>
                <option value="">Elegir</option>
                {(proveedores.datos ?? []).map((p) => (
                  <option key={p.idProveedor} value={p.idProveedor}>{p.razonSocial}</option>
                ))}
              </select>
            </Campo>
            <Campo etiqueta="Depósito receptor" id="rd-deposito">
              <select id="rd-deposito" value={cabecera.idDeposito} onChange={(e) => setCabecera({ ...cabecera, idDeposito: e.target.value })} required>
                <option value="">Elegir</option>
                {(depositos.datos ?? []).filter((d) => d.activo).map((d) => (
                  <option key={d.idDeposito} value={d.idDeposito}>{d.nombre}</option>
                ))}
              </select>
            </Campo>
            <Campo etiqueta="Número de remito" id="rd-remito">
              <input id="rd-remito" maxLength={50} value={cabecera.numeroRemito} onChange={(e) => setCabecera({ ...cabecera, numeroRemito: e.target.value })} />
            </Campo>
            <Campo etiqueta="Fecha del remito" id="rd-fecha">
              <input id="rd-fecha" type="date" value={cabecera.fechaRemito} onChange={(e) => setCabecera({ ...cabecera, fechaRemito: e.target.value })} />
            </Campo>
            <Campo etiqueta="Motivo" id="rd-motivo" ayuda="Queda en la recepción y explica por qué no hubo orden.">
              <input id="rd-motivo" maxLength={300} value={cabecera.motivo} onChange={(e) => setCabecera({ ...cabecera, motivo: e.target.value })} required />
            </Campo>
            <Campo etiqueta="Observación" id="rd-observacion">
              <input id="rd-observacion" maxLength={400} value={cabecera.observacion} onChange={(e) => setCabecera({ ...cabecera, observacion: e.target.value })} />
            </Campo>
          </div>

          <h4>Renglones</h4>
          {renglones.map((renglon, indice) => (
            <RenglonDirecto
              key={indice}
              indice={indice}
              renglon={renglon}
              productos={productos.datos?.elementos ?? []}
              onCambiar={(cambios) => cambiarRenglon(indice, cambios)}
              onQuitar={renglones.length > 1 ? () => setRenglones(renglones.filter((_, i) => i !== indice)) : null}
            />
          ))}

          <div className="acciones-formulario">
            <button type="button" className="quiet-action" onClick={() => setRenglones([...renglones, { ...RENGLON_VACIO }])}>
              Agregar renglón
            </button>
            <button type="submit" disabled={enviando}>Confirmar recepción directa</button>
          </div>
        </form>
      )}
    </section>
  )
}

function RenglonDirecto({ indice, renglon, productos, onCambiar, onQuitar }) {
  const presentaciones = useRecurso(
    () => (renglon.idProducto === '' ? Promise.resolve([]) : catalogo.productos.presentaciones(renglon.idProducto)),
    [renglon.idProducto],
  )

  const disponibles = (presentaciones.datos ?? []).filter((p) => p.activo && p.habilitadaCompra)
  const total = Number(renglon.cantidadRecibida || 0) * Number(renglon.costoUnitarioReal || 0)

  return (
    <div className="formulario-grilla">
      <Campo etiqueta="Producto" id={`rd-producto-${indice}`}>
        <select id={`rd-producto-${indice}`} value={renglon.idProducto} onChange={(e) => onCambiar({ idProducto: e.target.value, idPresentacion: '' })} required>
          <option value="">Elegir</option>
          {productos.map((p) => (
            <option key={p.idProducto} value={p.idProducto}>{p.nombre}</option>
          ))}
        </select>
      </Campo>

      <Campo etiqueta="Presentación" id={`rd-presentacion-${indice}`}>
        <select id={`rd-presentacion-${indice}`} value={renglon.idPresentacion} onChange={(e) => onCambiar({ idPresentacion: e.target.value })} required>
          <option value="">Elegir</option>
          {disponibles.map((p) => (
            <option key={p.idPresentacion} value={p.idPresentacion}>
              {p.nombre} (× {Number(p.factorBase)})
            </option>
          ))}
        </select>
      </Campo>

      <Campo etiqueta="Recibido" id={`rd-cantidad-${indice}`} ayuda="Cantidad de presentaciones, entera.">
        <input id={`rd-cantidad-${indice}`} type="number" step="1" min="1" value={renglon.cantidadRecibida} onChange={(e) => onCambiar({ cantidadRecibida: e.target.value })} required />
      </Campo>

      <Campo etiqueta="Rechazado" id={`rd-rechazado-${indice}`}>
        <input id={`rd-rechazado-${indice}`} type="number" step="1" min="0" value={renglon.cantidadRechazada} onChange={(e) => onCambiar({ cantidadRechazada: e.target.value })} />
      </Campo>

      <Campo etiqueta="Costo unitario" id={`rd-costo-${indice}`} ayuda="Obligatorio: no hay orden que lo aporte.">
        <input id={`rd-costo-${indice}`} type="number" step="0.01" min="0" value={renglon.costoUnitarioReal} onChange={(e) => onCambiar({ costoUnitarioReal: e.target.value })} required />
      </Campo>

      <Campo etiqueta="Total del renglón" id={`rd-total-${indice}`}>
        <input id={`rd-total-${indice}`} value={formatearImporte(total)} readOnly />
      </Campo>

      {onQuitar && (
        <div className="campo">
          <button type="button" className="quiet-action" onClick={onQuitar}>Quitar</button>
        </div>
      )}
    </div>
  )
}
