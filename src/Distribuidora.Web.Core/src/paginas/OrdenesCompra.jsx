import { useState } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { catalogo } from '../catalogoClient.js'
import { compras, ESTADOS_ORDEN, formatearImporte } from '../comprasClient.js'
import { organizacion } from '../inventarioClient.js'
import { Campo, Cargando, Mensaje, Paginacion, Tabla } from '../components/Ui.jsx'
import { useRecurso } from '../hooks/useRecurso.js'
import { useSesion } from '../sesion.js'

const RENGLON_VACIO = { idProducto: '', idPresentacion: '', cantidad: '', costoUnitario: '' }

export default function OrdenesCompra() {
  const { puedeAdministrar } = useSesion()
  const [parametros, setParametros] = useSearchParams()

  const idProveedor = parametros.get('idProveedor') ?? ''
  const idSucursal = parametros.get('idSucursal') ?? ''
  const estado = parametros.get('estado') ?? ''
  const numero = Number(parametros.get('numero') ?? 1)

  const proveedores = useRecurso(() => compras.proveedores.listar({}))
  const sucursales = useRecurso(() => organizacion.sucursales())
  const ordenes = useRecurso(
    () => compras.ordenes.buscar({ idProveedor, idSucursal, estado, numero, tamano: 25 }),
    [idProveedor, idSucursal, estado, numero],
  )

  const [creando, setCreando] = useState(false)
  const [cabecera, setCabecera] = useState({ idProveedor: '', idSucursal: '', observacion: '' })
  const [renglones, setRenglones] = useState([{ ...RENGLON_VACIO }])
  const [mensaje, setMensaje] = useState('')
  const [error, setError] = useState('')
  const [enviando, setEnviando] = useState(false)

  const productos = useRecurso(
    () => catalogo.productos.buscar({ estado: 'ACTIVO', comprable: true, tamano: 200 }),
    [],
  )

  function actualizarFiltro(clave, valor) {
    const siguiente = new URLSearchParams(parametros)
    if (valor === '') {
      siguiente.delete(clave)
    } else {
      siguiente.set(clave, valor)
    }
    siguiente.delete('numero')
    setParametros(siguiente)
  }

  function cambiarPagina(pagina) {
    const siguiente = new URLSearchParams(parametros)
    siguiente.set('numero', String(pagina))
    setParametros(siguiente)
  }

  function cambiarRenglon(indice, cambios) {
    setRenglones(renglones.map((renglon, i) => (i === indice ? { ...renglon, ...cambios } : renglon)))
  }

  async function crear(evento) {
    evento.preventDefault()
    setEnviando(true)
    setError('')
    setMensaje('')

    try {
      const creada = await compras.ordenes.crear({
        idProveedor: Number(cabecera.idProveedor),
        idSucursal: Number(cabecera.idSucursal),
        observacion: cabecera.observacion || null,
        renglones: renglones.map((renglon) => ({
          idProducto: Number(renglon.idProducto),
          idPresentacion: Number(renglon.idPresentacion),
          cantidad: Number(renglon.cantidad),
          costoUnitario: Number(renglon.costoUnitario),
        })),
      })

      setMensaje(`Orden ${creada.numero} creada en borrador. Todavía no mueve inventario.`)
      setCreando(false)
      setCabecera({ idProveedor: '', idSucursal: '', observacion: '' })
      setRenglones([{ ...RENGLON_VACIO }])
      ordenes.recargar()
    } catch (fallo) {
      setError(fallo.message)
    } finally {
      setEnviando(false)
    }
  }

  const columnas = [
    {
      clave: 'numero',
      titulo: 'Orden',
      render: (f) => <Link to={`/compras/ordenes/${f.idOrden}`}>{f.numero}</Link>,
    },
    { clave: 'proveedor', titulo: 'Proveedor', render: (f) => f.razonSocialProveedor },
    {
      clave: 'estado',
      titulo: 'Estado',
      render: (f) => <span className="etiqueta">{ESTADOS_ORDEN[f.estado] ?? f.estado}</span>,
    },
    { clave: 'total', titulo: 'Total', render: (f) => <strong>{formatearImporte(f.total)}</strong> },
    {
      clave: 'fecha',
      titulo: 'Emisión',
      render: (f) => (f.fechaEmision ? new Date(f.fechaEmision).toLocaleDateString() : '—'),
    },
  ]

  return (
    <section>
      <header className="pagina-encabezado">
        <div>
          <p className="eyebrow">Compras</p>
          <h2>Órdenes de compra</h2>
          <p className="ayuda">
            Una orden expresa lo solicitado. El inventario aumenta recién cuando se confirma una
            recepción contra ella.
          </p>
        </div>
        {puedeAdministrar && (
          <button type="button" onClick={() => setCreando(!creando)} disabled={enviando}>
            Nueva orden
          </button>
        )}
      </header>

      <Mensaje error={error || ordenes.error} exito={mensaje} />

      <form className="formulario-fila" onSubmit={(e) => e.preventDefault()}>
        <Campo etiqueta="Proveedor" id="oc-proveedor">
          <select id="oc-proveedor" value={idProveedor} onChange={(e) => actualizarFiltro('idProveedor', e.target.value)}>
            <option value="">Todos</option>
            {(proveedores.datos ?? []).map((p) => (
              <option key={p.idProveedor} value={p.idProveedor}>{p.razonSocial}</option>
            ))}
          </select>
        </Campo>
        <Campo etiqueta="Sucursal" id="oc-sucursal">
          <select id="oc-sucursal" value={idSucursal} onChange={(e) => actualizarFiltro('idSucursal', e.target.value)}>
            <option value="">Todas</option>
            {(sucursales.datos ?? []).map((s) => (
              <option key={s.idSucursal} value={s.idSucursal}>{s.nombre}</option>
            ))}
          </select>
        </Campo>
        <Campo etiqueta="Estado" id="oc-estado">
          <select id="oc-estado" value={estado} onChange={(e) => actualizarFiltro('estado', e.target.value)}>
            <option value="">Todos</option>
            {Object.entries(ESTADOS_ORDEN).map(([valor, titulo]) => (
              <option key={valor} value={valor}>{titulo}</option>
            ))}
          </select>
        </Campo>
      </form>

      {creando && (
        <form className="formulario-panel" onSubmit={crear}>
          <h3>Nueva orden</h3>
          <p className="ayuda">
            La orden pertenece a una sola sucursal y se recibe en uno de sus depósitos. Los importes
            usan la moneda única de la instalación.
          </p>

          <div className="formulario-grilla">
            <Campo etiqueta="Proveedor" id="nueva-proveedor">
              <select id="nueva-proveedor" value={cabecera.idProveedor} onChange={(e) => setCabecera({ ...cabecera, idProveedor: e.target.value })} required>
                <option value="">Elegir</option>
                {(proveedores.datos ?? []).filter((p) => p.activo).map((p) => (
                  <option key={p.idProveedor} value={p.idProveedor}>{p.razonSocial}</option>
                ))}
              </select>
            </Campo>
            <Campo etiqueta="Sucursal" id="nueva-sucursal">
              <select id="nueva-sucursal" value={cabecera.idSucursal} onChange={(e) => setCabecera({ ...cabecera, idSucursal: e.target.value })} required>
                <option value="">Elegir</option>
                {(sucursales.datos ?? []).filter((s) => s.activo).map((s) => (
                  <option key={s.idSucursal} value={s.idSucursal}>{s.nombre}</option>
                ))}
              </select>
            </Campo>
            <Campo etiqueta="Observación" id="nueva-observacion">
              <input id="nueva-observacion" maxLength={500} value={cabecera.observacion} onChange={(e) => setCabecera({ ...cabecera, observacion: e.target.value })} />
            </Campo>
          </div>

          <h4>Renglones</h4>
          {renglones.map((renglon, indice) => (
            <RenglonNuevo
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
            <button type="submit" disabled={enviando}>Crear borrador</button>
            <button type="button" className="quiet-action" onClick={() => setCreando(false)}>Cancelar</button>
          </div>
        </form>
      )}

      {ordenes.cargando ? (
        <Cargando />
      ) : (
        <>
          <Tabla
            columnas={columnas}
            filas={ordenes.datos?.elementos ?? []}
            clave={(f) => f.idOrden}
            vacio="Todavía no hay órdenes de compra."
          />
          <Paginacion pagina={ordenes.datos} onCambiar={cambiarPagina} />
        </>
      )}
    </section>
  )
}

function RenglonNuevo({ indice, renglon, productos, onCambiar, onQuitar }) {
  const presentaciones = useRecurso(
    () => (renglon.idProducto === '' ? Promise.resolve([]) : catalogo.productos.presentaciones(renglon.idProducto)),
    [renglon.idProducto],
  )

  const disponibles = (presentaciones.datos ?? []).filter((p) => p.activo && p.habilitadaCompra)
  const subtotal = Number(renglon.cantidad || 0) * Number(renglon.costoUnitario || 0)

  return (
    <div className="formulario-grilla">
      <Campo etiqueta="Producto" id={`ren-producto-${indice}`}>
        <select
          id={`ren-producto-${indice}`}
          value={renglon.idProducto}
          onChange={(e) => onCambiar({ idProducto: e.target.value, idPresentacion: '' })}
          required
        >
          <option value="">Elegir</option>
          {productos.map((p) => (
            <option key={p.idProducto} value={p.idProducto}>{p.nombre}</option>
          ))}
        </select>
      </Campo>

      <Campo etiqueta="Presentación" id={`ren-presentacion-${indice}`} ayuda="Solo las habilitadas para compra.">
        <select
          id={`ren-presentacion-${indice}`}
          value={renglon.idPresentacion}
          onChange={(e) => onCambiar({ idPresentacion: e.target.value })}
          required
        >
          <option value="">Elegir</option>
          {disponibles.map((p) => (
            <option key={p.idPresentacion} value={p.idPresentacion}>
              {p.nombre} (× {Number(p.factorBase)})
            </option>
          ))}
        </select>
      </Campo>

      <Campo etiqueta="Cantidad" id={`ren-cantidad-${indice}`} ayuda="Cantidad de presentaciones, entera.">
        <input id={`ren-cantidad-${indice}`} type="number" step="1" min="1" value={renglon.cantidad} onChange={(e) => onCambiar({ cantidad: e.target.value })} required />
      </Campo>

      <Campo etiqueta="Costo unitario" id={`ren-costo-${indice}`}>
        <input id={`ren-costo-${indice}`} type="number" step="0.01" min="0" value={renglon.costoUnitario} onChange={(e) => onCambiar({ costoUnitario: e.target.value })} required />
      </Campo>

      <Campo etiqueta="Subtotal" id={`ren-subtotal-${indice}`}>
        <input id={`ren-subtotal-${indice}`} value={formatearImporte(subtotal)} readOnly />
      </Campo>

      {onQuitar && (
        <div className="campo">
          <button type="button" className="quiet-action" onClick={onQuitar}>Quitar</button>
        </div>
      )}
    </div>
  )
}
