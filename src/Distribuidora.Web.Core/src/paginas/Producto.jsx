import { useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { calcularFactor, catalogo } from '../catalogoClient.js'
import { Campo, Cargando, Casilla, Confirmacion, Mensaje, Tabla } from '../components/Ui.jsx'
import { useRecurso } from '../hooks/useRecurso.js'
import { useSesion } from '../sesion.js'

const PRESENTACION_VACIA = {
  sku: '',
  nombre: '',
  nivel: '',
  cantidadContenida: '',
  idUnidadContenida: '',
  habilitadaCompra: false,
  habilitadaVenta: true,
  esBase: false,
  contenedorReposicion: false,
  controlaCerrada: false,
  permiteApertura: false,
}

export default function Producto() {
  const { idProducto } = useParams()
  const { puedeAdministrar } = useSesion()

  const producto = useRecurso(() => catalogo.productos.obtener(idProducto), [idProducto])
  const presentaciones = useRecurso(() => catalogo.productos.presentaciones(idProducto), [idProducto])
  const unidades = useRecurso(() => catalogo.unidades())

  const [nueva, setNueva] = useState(null)
  const [editando, setEditando] = useState(null)
  const [composicion, setComposicion] = useState(null)
  const [codigos, setCodigos] = useState(null)
  const [mensaje, setMensaje] = useState('')
  const [errorAccion, setErrorAccion] = useState('')
  const [enviando, setEnviando] = useState(false)
  const [confirmacion, setConfirmacion] = useState(null)

  const listaUnidades = unidades.datos ?? []
  const unidadBase = listaUnidades.find((u) => u.idUnidad === producto.datos?.idUnidadBase)
  const unidadContenida = listaUnidades.find((u) => String(u.idUnidad) === String(nueva?.idUnidadContenida))
  const factorPrevisto = nueva ? calcularFactor(nueva.cantidadContenida, unidadContenida, unidadBase) : null

  function limpiarAvisos() {
    setMensaje('')
    setErrorAccion('')
  }

  async function ejecutar(accion, textoExito) {
    setEnviando(true)
    limpiarAvisos()

    try {
      await accion()
      setMensaje(textoExito)
      producto.recargar()
      presentaciones.recargar()
      return true
    } catch (fallo) {
      setErrorAccion(fallo.message)
      return false
    } finally {
      setEnviando(false)
    }
  }

  async function crearPresentacion(evento) {
    evento.preventDefault()

    const creada = await ejecutar(
      () =>
        catalogo.productos.crearPresentacion(idProducto, {
          sku: nueva.sku,
          nombre: nueva.nombre,
          nivel: nueva.nivel === '' ? null : nueva.nivel,
          cantidadContenida: Number(nueva.cantidadContenida),
          idUnidadContenida: Number(nueva.idUnidadContenida),
          habilitadaCompra: nueva.habilitadaCompra,
          habilitadaVenta: nueva.habilitadaVenta,
          esBase: nueva.esBase,
          contenedorReposicion: nueva.contenedorReposicion,
          controlaCerrada: nueva.controlaCerrada,
          permiteApertura: nueva.permiteApertura,
        }),
      'Presentación creada.',
    )

    if (creada) {
      setNueva(null)
    }
  }

  async function guardarPresentacion(evento) {
    evento.preventDefault()

    const guardada = await ejecutar(
      () =>
        catalogo.presentaciones.actualizar(editando.idPresentacion, {
          nombre: editando.nombre,
          habilitadaCompra: editando.habilitadaCompra,
          habilitadaVenta: editando.habilitadaVenta,
          controlaCerrada: editando.controlaCerrada,
          permiteApertura: editando.permiteApertura,
        }),
      'Presentación actualizada.',
    )

    if (guardada) {
      setEditando(null)
    }
  }

  async function guardarComposicion(evento) {
    evento.preventDefault()

    const guardada = await ejecutar(
      () =>
        catalogo.presentaciones.definirComposicion(composicion.padre.idPresentacion, {
          idPresentacionHija: Number(composicion.idHija),
          cantidad: Number(composicion.cantidad),
        }),
      'Composición registrada.',
    )

    if (guardada) {
      setComposicion(null)
    }
  }

  async function abrirCodigos(presentacion) {
    limpiarAvisos()
    try {
      const lista = await catalogo.presentaciones.codigosBarras(presentacion.idPresentacion)
      setCodigos({ presentacion, lista, nuevo: '' })
    } catch (fallo) {
      setErrorAccion(fallo.message)
    }
  }

  async function agregarCodigo(evento) {
    evento.preventDefault()
    setEnviando(true)
    limpiarAvisos()

    try {
      await catalogo.presentaciones.agregarCodigo(codigos.presentacion.idPresentacion, { codigo: codigos.nuevo })
      const lista = await catalogo.presentaciones.codigosBarras(codigos.presentacion.idPresentacion)
      setCodigos({ ...codigos, lista, nuevo: '' })
      setMensaje('Código de barras agregado.')
    } catch (fallo) {
      setErrorAccion(fallo.message)
    } finally {
      setEnviando(false)
    }
  }

  async function quitarCodigo(idCodigo) {
    setEnviando(true)
    limpiarAvisos()

    try {
      await catalogo.presentaciones.inactivarCodigo(idCodigo)
      const lista = await catalogo.presentaciones.codigosBarras(codigos.presentacion.idPresentacion)
      setCodigos({ ...codigos, lista })
      setMensaje('Código inactivado. No podrá reutilizarse en otra presentación.')
    } catch (fallo) {
      setErrorAccion(fallo.message)
    } finally {
      setEnviando(false)
    }
  }

  if (producto.cargando || unidades.cargando) {
    return <Cargando />
  }

  if (producto.error) {
    return (
      <section>
        <Mensaje error={producto.error} />
        <Link to="/catalogo/productos">Volver al catálogo</Link>
      </section>
    )
  }

  const datos = producto.datos
  const lista = presentaciones.datos ?? []
  const esEmpaquetado = datos.tipoFisico === 'UNITARIO_EMPAQUETADO'

  const columnas = [
    { clave: 'nombre', titulo: 'Presentación', render: (f) => f.nombre },
    { clave: 'sku', titulo: 'SKU', render: (f) => <code>{f.sku}</code> },
    { clave: 'nivel', titulo: 'Nivel', render: (f) => f.nivel?.toLowerCase() ?? '—' },
    {
      clave: 'factor',
      titulo: `Equivale a (${unidadBase?.simbolo ?? 'base'})`,
      render: (f) => <strong>{Number(f.factorBase)}</strong>,
    },
    {
      clave: 'modalidad',
      titulo: 'Habilitada para',
      render: (f) => (
        <span className="capacidades">
          {f.habilitadaCompra && <span className="etiqueta">compra</span>}
          {f.habilitadaVenta && <span className="etiqueta">venta</span>}
          {!f.habilitadaCompra && !f.habilitadaVenta && <span className="ayuda">sin habilitar</span>}
        </span>
      ),
    },
    {
      clave: 'estado',
      titulo: 'Estado',
      render: (f) => (
        <span className={f.activo ? 'etiqueta etiqueta-activo' : 'etiqueta'}>{f.activo ? 'activa' : 'inactiva'}</span>
      ),
    },
    {
      clave: 'acciones',
      titulo: 'Acciones',
      render: (f) => (
        <div className="acciones-fila">
          <button type="button" className="quiet-action" onClick={() => abrirCodigos(f)}>Códigos</button>
          {puedeAdministrar && (
            <>
              <button type="button" className="quiet-action" onClick={() => { limpiarAvisos(); setEditando({ ...f }) }}>
                Editar
              </button>
              {esEmpaquetado && (
                <button
                  type="button"
                  className="quiet-action"
                  onClick={() => { limpiarAvisos(); setComposicion({ padre: f, idHija: '', cantidad: '' }) }}
                >
                  Composición
                </button>
              )}
              <button
                type="button"
                className="quiet-action"
                onClick={() => setConfirmacion({ presentacion: f })}
              >
                {f.activo ? 'Inactivar' : 'Activar'}
              </button>
            </>
          )}
        </div>
      ),
    },
  ]

  return (
    <section>
      <header className="pagina-encabezado">
        <div>
          <p className="eyebrow">
            <Link to="/catalogo/productos">Productos</Link> · {datos.codigo}
          </p>
          <h2>{datos.nombre}</h2>
          <p className="role">
            {datos.tipoFisico.replace('_', ' ').toLowerCase()} · unidad base {unidadBase?.nombre ?? '—'}
            {datos.ventaGranel && ` · granel desde ${datos.cantidadMinimaVenta} cada ${datos.incrementoVenta}`}
          </p>
        </div>
        <div className="acciones-fila">
          <span className={`etiqueta etiqueta-${datos.estado.toLowerCase()}`}>{datos.estado.toLowerCase()}</span>
          {puedeAdministrar && datos.estado !== 'INACTIVO' && (
            <>
              {datos.estado === 'BORRADOR' && (
                <button type="button" disabled={enviando} onClick={() => ejecutar(() => catalogo.productos.activar(idProducto), 'Producto activado.')}>
                  Activar
                </button>
              )}
              <button type="button" className="quiet-action" onClick={() => setConfirmacion({ producto: datos })}>
                Inactivar
              </button>
            </>
          )}
        </div>
      </header>

      <Mensaje error={presentaciones.error || errorAccion} exito={mensaje} />

      {datos.estado === 'BORRADOR' && (
        <p className="ayuda">
          Para activarlo hace falta una configuración completa: si se compra necesita una presentación de compra,
          y si se vende una presentación de venta o una modalidad de granel válida.
        </p>
      )}

      <div className="pagina-encabezado">
        <h3>Presentaciones</h3>
        {puedeAdministrar && datos.estado !== 'INACTIVO' && (
          <button type="button" onClick={() => { limpiarAvisos(); setNueva(nueva ? null : { ...PRESENTACION_VACIA }) }}>
            {nueva ? 'Cerrar' : 'Nueva presentación'}
          </button>
        )}
      </div>

      {nueva && (
        <form className="formulario-panel" onSubmit={crearPresentacion}>
          <div className="formulario-grilla">
            <Campo etiqueta="SKU" id="pres-sku">
              <input id="pres-sku" value={nueva.sku} onChange={(e) => setNueva({ ...nueva, sku: e.target.value })} maxLength={50} required />
            </Campo>
            <Campo etiqueta="Nombre comercial" id="pres-nombre">
              <input id="pres-nombre" value={nueva.nombre} onChange={(e) => setNueva({ ...nueva, nombre: e.target.value })} maxLength={200} required />
            </Campo>
            <Campo etiqueta="Cantidad contenida" id="pres-cantidad">
              <input id="pres-cantidad" type="number" step="0.000001" min="0" value={nueva.cantidadContenida} onChange={(e) => setNueva({ ...nueva, cantidadContenida: e.target.value })} required />
            </Campo>
            <Campo etiqueta="Unidad de la cantidad" id="pres-unidad">
              <select id="pres-unidad" value={nueva.idUnidadContenida} onChange={(e) => setNueva({ ...nueva, idUnidadContenida: e.target.value })} required>
                <option value="">Elegir</option>
                {listaUnidades
                  .filter((u) => u.idTipoMedicion === unidadBase?.idTipoMedicion)
                  .map((u) => (
                    <option key={u.idUnidad} value={u.idUnidad}>{u.nombre} ({u.simbolo})</option>
                  ))}
              </select>
            </Campo>
            {esEmpaquetado && (
              <Campo etiqueta="Nivel" id="pres-nivel" ayuda="La caja contiene blísteres o unidades; el blíster contiene unidades.">
                <select id="pres-nivel" value={nueva.nivel} onChange={(e) => setNueva({ ...nueva, nivel: e.target.value })} required>
                  <option value="">Elegir</option>
                  <option value="CAJA">Caja</option>
                  <option value="BLISTER">Blíster</option>
                  <option value="UNIDAD">Unidad</option>
                </select>
              </Campo>
            )}
          </div>

          <p className="vista-previa">
            {factorPrevisto === null
              ? 'Completá cantidad y unidad para ver la equivalencia.'
              : `Equivale a ${factorPrevisto} ${unidadBase?.simbolo ?? ''} por presentación. Dos unidades serían ${factorPrevisto * 2} ${unidadBase?.simbolo ?? ''}.`}
          </p>

          <fieldset className="capacidades-grupo">
            <legend>Modalidad</legend>
            <Casilla etiqueta="Se compra en esta presentación" id="pres-compra" checked={nueva.habilitadaCompra} onChange={(v) => setNueva({ ...nueva, habilitadaCompra: v })} />
            <Casilla etiqueta="Se vende en esta presentación" id="pres-venta" checked={nueva.habilitadaVenta} onChange={(v) => setNueva({ ...nueva, habilitadaVenta: v })} />
            <Casilla etiqueta="Es la presentación base (factor 1)" id="pres-base" checked={nueva.esBase} onChange={(v) => setNueva({ ...nueva, esBase: v })} />
            {datos.tipoFisico === 'GRANEL' && (
              <Casilla etiqueta="Contenedor de reposición" id="pres-contenedor" checked={nueva.contenedorReposicion} onChange={(v) => setNueva({ ...nueva, contenedorReposicion: v })} />
            )}
            <Casilla etiqueta="Se controla cerrada" id="pres-cerrada" checked={nueva.controlaCerrada} onChange={(v) => setNueva({ ...nueva, controlaCerrada: v, permiteApertura: v ? nueva.permiteApertura : false })} />
            <Casilla etiqueta="Puede abrirse" id="pres-apertura" checked={nueva.permiteApertura} onChange={(v) => setNueva({ ...nueva, permiteApertura: v })} disabled={!nueva.controlaCerrada} />
          </fieldset>

          <div className="acciones-formulario">
            <button type="submit" disabled={enviando}>Crear presentación</button>
            <button type="button" className="quiet-action" onClick={() => setNueva(null)}>Cancelar</button>
          </div>
        </form>
      )}

      {editando && (
        <form className="formulario-panel" onSubmit={guardarPresentacion}>
          <h3>Editar {editando.sku}</h3>
          <p className="ayuda">
            La cantidad, la unidad y el factor no se editan: cambiarlos reescribiría el historial.
            Para eso hay que inactivar esta presentación y crear otra.
          </p>
          <Campo etiqueta="Nombre comercial" id="edit-nombre">
            <input id="edit-nombre" value={editando.nombre} onChange={(e) => setEditando({ ...editando, nombre: e.target.value })} maxLength={200} required />
          </Campo>
          <fieldset className="capacidades-grupo">
            <legend>Modalidad</legend>
            <Casilla etiqueta="Se compra" id="edit-compra" checked={editando.habilitadaCompra} onChange={(v) => setEditando({ ...editando, habilitadaCompra: v })} />
            <Casilla etiqueta="Se vende" id="edit-venta" checked={editando.habilitadaVenta} onChange={(v) => setEditando({ ...editando, habilitadaVenta: v })} />
            <Casilla etiqueta="Se controla cerrada" id="edit-cerrada" checked={editando.controlaCerrada} onChange={(v) => setEditando({ ...editando, controlaCerrada: v, permiteApertura: v ? editando.permiteApertura : false })} />
            <Casilla etiqueta="Puede abrirse" id="edit-apertura" checked={editando.permiteApertura} onChange={(v) => setEditando({ ...editando, permiteApertura: v })} disabled={!editando.controlaCerrada} />
          </fieldset>
          <div className="acciones-formulario">
            <button type="submit" disabled={enviando}>Guardar</button>
            <button type="button" className="quiet-action" onClick={() => setEditando(null)}>Cancelar</button>
          </div>
        </form>
      )}

      {composicion && (
        <form className="formulario-panel" onSubmit={guardarComposicion}>
          <h3>Composición de {composicion.padre.sku}</h3>
          <p className="ayuda">
            La cantidad debe conciliar con los factores: {composicion.padre.nombre} equivale a {Number(composicion.padre.factorBase)} {unidadBase?.simbolo}.
          </p>
          <div className="formulario-grilla">
            <Campo etiqueta="Contiene" id="comp-hija">
              <select id="comp-hija" value={composicion.idHija} onChange={(e) => setComposicion({ ...composicion, idHija: e.target.value })} required>
                <option value="">Elegir</option>
                {lista
                  .filter((p) => p.idPresentacion !== composicion.padre.idPresentacion)
                  .map((p) => (
                    <option key={p.idPresentacion} value={p.idPresentacion}>
                      {p.nombre} ({Number(p.factorBase)} {unidadBase?.simbolo})
                    </option>
                  ))}
              </select>
            </Campo>
            <Campo etiqueta="Cantidad" id="comp-cantidad">
              <input id="comp-cantidad" type="number" step="1" min="1" value={composicion.cantidad} onChange={(e) => setComposicion({ ...composicion, cantidad: e.target.value })} required />
            </Campo>
          </div>
          <div className="acciones-formulario">
            <button type="submit" disabled={enviando}>Registrar</button>
            <button type="button" className="quiet-action" onClick={() => setComposicion(null)}>Cancelar</button>
          </div>
        </form>
      )}

      {codigos && (
        <div className="formulario-panel">
          <div className="pagina-encabezado">
            <h3>Códigos de barras de {codigos.presentacion.sku}</h3>
            <button type="button" className="quiet-action" onClick={() => setCodigos(null)}>Cerrar</button>
          </div>
          <p className="ayuda">Un código identifica una sola presentación y no se reutiliza, ni siquiera tras inactivarlo.</p>

          {codigos.lista.length === 0 ? (
            <p className="status">Sin códigos registrados.</p>
          ) : (
            <ul className="lista-codigos">
              {codigos.lista.map((codigo) => (
                <li key={codigo.idCodigoBarras}>
                  <code>{codigo.codigo}</code>
                  <span className={codigo.activo ? 'etiqueta etiqueta-activo' : 'etiqueta'}>
                    {codigo.activo ? 'activo' : 'inactivo'}
                  </span>
                  {puedeAdministrar && codigo.activo && (
                    <button type="button" className="quiet-action" disabled={enviando} onClick={() => quitarCodigo(codigo.idCodigoBarras)}>
                      Inactivar
                    </button>
                  )}
                </li>
              ))}
            </ul>
          )}

          {puedeAdministrar && (
            <form className="formulario-fila" onSubmit={agregarCodigo}>
              <Campo etiqueta="Nuevo código" id="codigo-nuevo">
                <input id="codigo-nuevo" value={codigos.nuevo} onChange={(e) => setCodigos({ ...codigos, nuevo: e.target.value })} maxLength={64} required />
              </Campo>
              <div className="acciones-formulario">
                <button type="submit" disabled={enviando}>Agregar</button>
              </div>
            </form>
          )}
        </div>
      )}

      {presentaciones.cargando ? (
        <Cargando />
      ) : (
        <Tabla columnas={columnas} filas={lista} clave={(f) => f.idPresentacion} vacio="Todavía no tiene presentaciones." />
      )}

      <Confirmacion
        abierto={confirmacion !== null}
        titulo={confirmacion?.producto ? 'Inactivar producto' : confirmacion?.presentacion.activo ? 'Inactivar presentación' : 'Activar presentación'}
        detalle={
          confirmacion?.producto
            ? 'No podrá usarse en operaciones nuevas y no vuelve a borrador. Conserva todo su historial.'
            : confirmacion?.presentacion.activo
              ? 'Dejará de ofrecerse. Si es la última modalidad de un producto activo, la operación se rechaza.'
              : 'Volverá a estar disponible.'
        }
        onConfirmar={() => {
          const actual = confirmacion
          setConfirmacion(null)
          if (actual.producto) {
            ejecutar(() => catalogo.productos.inactivar(idProducto), 'Producto inactivado.')
          } else if (actual.presentacion.activo) {
            ejecutar(() => catalogo.presentaciones.inactivar(actual.presentacion.idPresentacion), 'Presentación inactivada.')
          } else {
            ejecutar(() => catalogo.presentaciones.activar(actual.presentacion.idPresentacion), 'Presentación activada.')
          }
        }}
        onCancelar={() => setConfirmacion(null)}
      />
    </section>
  )
}
