import { useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { catalogo } from '../catalogoClient.js'
import {
  aInstante,
  aValorLocal,
  claseVigencia,
  estadoVigencia,
  ETIQUETAS_VIGENCIA,
  formatearFecha,
  formatearImporte,
  precios,
} from '../preciosClient.js'
import { Campo, Cargando, Confirmacion, Mensaje, Paginacion, Tabla } from '../components/Ui.jsx'
import { useRecurso } from '../hooks/useRecurso.js'
import { useSesion } from '../sesion.js'

const SECCIONES = [
  { clave: 'precios', titulo: 'Importes' },
  { clave: 'faltantes', titulo: 'Faltantes' },
  { clave: 'masiva', titulo: 'Actualización masiva' },
]

/** El granel no tiene presentación: es la modalidad por unidad base. */
const GRANEL = 'granel'

export default function ListaPrecios() {
  const { idLista } = useParams()
  const { puedeAdministrar } = useSesion()

  const [seccion, setSeccion] = useState('precios')
  const [mensaje, setMensaje] = useState('')
  const [error, setError] = useState('')
  const [enviando, setEnviando] = useState(false)

  const lista = useRecurso(() => precios.listas.obtener(idLista), [idLista])

  function reportar(fallo) {
    setError(fallo.message)
  }

  async function operar(accion, textoExito, recargar) {
    setEnviando(true)
    setError('')
    setMensaje('')

    try {
      await accion()
      setMensaje(textoExito)
      recargar?.()
      return true
    } catch (fallo) {
      reportar(fallo)
      return false
    } finally {
      setEnviando(false)
    }
  }

  if (lista.cargando) {
    return <Cargando />
  }

  if (!lista.datos) {
    return (
      <section>
        <Mensaje error={lista.error || 'La lista no existe.'} />
        <Link to="/precios/listas">Volver a las listas</Link>
      </section>
    )
  }

  return (
    <section>
      <header className="pagina-encabezado">
        <div>
          <p className="eyebrow">
            <Link to="/precios/listas">Listas de precios</Link>
          </p>
          <h2>{lista.datos.nombre}</h2>
          <div className="acciones-fila">
            <code>{lista.datos.codigo}</code>
            <span className={lista.datos.activo ? 'etiqueta etiqueta-activo' : 'etiqueta etiqueta-inactivo'}>
              {lista.datos.activo ? 'activa' : 'inactiva'}
            </span>
            {lista.datos.esPredeterminada && <span className="etiqueta">predeterminada</span>}
          </div>
        </div>
      </header>

      <Mensaje error={error} exito={mensaje} />

      <nav className="acciones-fila" aria-label="Secciones de la lista">
        {SECCIONES.map((entrada) => (
          <button
            key={entrada.clave}
            type="button"
            className={seccion === entrada.clave ? undefined : 'quiet-action'}
            onClick={() => {
              setSeccion(entrada.clave)
              setMensaje('')
              setError('')
            }}
          >
            {entrada.titulo}
          </button>
        ))}
      </nav>

      {seccion === 'precios' && (
        <Importes
          idLista={idLista}
          listaActiva={lista.datos.activo}
          puedeAdministrar={puedeAdministrar}
          enviando={enviando}
          operar={operar}
        />
      )}

      {seccion === 'faltantes' && <Faltantes idLista={idLista} />}

      {seccion === 'masiva' && (
        <Masiva
          idLista={idLista}
          listaActiva={lista.datos.activo}
          puedeAdministrar={puedeAdministrar}
          enviando={enviando}
          operar={operar}
          reportar={reportar}
        />
      )}
    </section>
  )
}

function Importes({ idLista, listaActiva, puedeAdministrar, enviando, operar }) {
  const [texto, setTexto] = useState('')
  const [estado, setEstado] = useState('Vigente')
  const [numero, setNumero] = useState(1)
  const [alta, setAlta] = useState(false)
  const [cierre, setCierre] = useState(null)
  const [historial, setHistorial] = useState(null)

  const pagina = useRecurso(
    () => precios.importes.buscar(idLista, { texto, estado, numero, tamano: 25 }),
    [idLista, texto, estado, numero],
  )

  const columnas = [
    { clave: 'codigo', titulo: 'Código', render: (f) => <code>{f.codigoProducto}</code> },
    { clave: 'producto', titulo: 'Producto', render: (f) => f.nombreProducto },
    {
      clave: 'modalidad',
      titulo: 'Modalidad',
      render: (f) =>
        f.skuPresentacion ? (
          `${f.skuPresentacion} · ${f.nombrePresentacion}`
        ) : (
          <span className="etiqueta">granel</span>
        ),
    },
    { clave: 'importe', titulo: 'Importe', render: (f) => formatearImporte(f.precio.importe) },
    { clave: 'desde', titulo: 'Desde', render: (f) => formatearFecha(f.precio.vigencia.desde) },
    { clave: 'hasta', titulo: 'Hasta', render: (f) => formatearFecha(f.precio.vigencia.hasta) },
    {
      clave: 'estado',
      titulo: 'Estado',
      render: (f) => {
        const actual = estadoVigencia(f.precio.vigencia)
        return <span className={claseVigencia(actual)}>{ETIQUETAS_VIGENCIA[actual]}</span>
      },
    },
    {
      clave: 'acciones',
      titulo: 'Acciones',
      render: (f) => (
        <div className="acciones-fila">
          <button
            type="button"
            className="quiet-action"
            onClick={() =>
              setHistorial({
                idProducto: f.precio.idProducto,
                idPresentacion: f.precio.idPresentacion,
              })
            }
          >
            Historial
          </button>
          {puedeAdministrar && estadoVigencia(f.precio.vigencia) !== 'Vencida' && (
            <button type="button" className="quiet-action" disabled={enviando} onClick={() => setCierre(f)}>
              Terminar vigencia
            </button>
          )}
        </div>
      ),
    },
  ]

  return (
    <>
      <div className="pagina-encabezado">
        <p className="ayuda">
          Cada fila es un importe con su tramo de vigencia. Cargar un importe que arranca mientras
          rige otro termina el anterior en ese instante: no se pisan y ninguno se pierde.
        </p>
        {puedeAdministrar && listaActiva && (
          <button type="button" onClick={() => setAlta(true)} disabled={enviando}>
            Cargar importe
          </button>
        )}
      </div>

      <form className="formulario-fila" onSubmit={(e) => e.preventDefault()}>
        <Campo etiqueta="Buscar" id="pi-texto">
          <input
            id="pi-texto"
            value={texto}
            onChange={(e) => {
              setTexto(e.target.value)
              setNumero(1)
            }}
            placeholder="Producto, código o SKU"
          />
        </Campo>
        <Campo etiqueta="Vigencia" id="pi-estado">
          <select
            id="pi-estado"
            value={estado}
            onChange={(e) => {
              setEstado(e.target.value)
              setNumero(1)
            }}
          >
            <option value="">Todas</option>
            <option value="Vigente">Vigentes</option>
            <option value="Futura">Futuras</option>
            <option value="Vencida">Vencidas</option>
          </select>
        </Campo>
      </form>

      {alta && (
        <AltaImporte
          idLista={idLista}
          enviando={enviando}
          onCerrar={() => setAlta(false)}
          onGuardado={() => {
            setAlta(false)
            pagina.recargar()
          }}
          operar={operar}
        />
      )}

      <Mensaje error={pagina.error} />

      {pagina.cargando ? (
        <Cargando />
      ) : (
        <>
          <Tabla
            columnas={columnas}
            filas={pagina.datos?.elementos ?? []}
            clave={(f) => f.precio.idPrecio}
            vacio="La lista no tiene importes para ese filtro."
          />
          <Paginacion pagina={pagina.datos} onCambiar={setNumero} />
        </>
      )}

      {historial && (
        <Historial
          idLista={idLista}
          idProducto={historial.idProducto}
          idPresentacion={historial.idPresentacion}
          onCerrar={() => setHistorial(null)}
        />
      )}

      <Confirmacion
        abierto={cierre !== null}
        titulo="Terminar la vigencia"
        detalle="El importe deja de regir desde ahora. No se borra: queda con su tramo cerrado para los documentos que lo usaron."
        onConfirmar={async () => {
          const objetivo = cierre
          setCierre(null)
          await operar(
            () => precios.importes.cerrar(objetivo.precio.idPrecio, new Date().toISOString()),
            'Vigencia terminada.',
            pagina.recargar,
          )
        }}
        onCancelar={() => setCierre(null)}
      />
    </>
  )
}

function AltaImporte({ idLista, enviando, onCerrar, onGuardado, operar }) {
  const [busqueda, setBusqueda] = useState('')
  const [idProducto, setIdProducto] = useState('')
  const [modalidad, setModalidad] = useState('')
  const [importe, setImporte] = useState('')
  const [desde, setDesde] = useState(aValorLocal())
  const [hasta, setHasta] = useState('')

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

  const vendibles = (presentaciones.datos ?? []).filter(
    (presentacion) => presentacion.activo && presentacion.habilitadaVenta,
  )

  async function guardar(evento) {
    evento.preventDefault()

    const guardado = await operar(
      () =>
        precios.importes.registrar(idLista, {
          idProducto: Number(idProducto),
          idPresentacion: modalidad === GRANEL ? null : Number(modalidad),
          importe: Number(importe),
          desde: aInstante(desde),
          hasta: aInstante(hasta),
        }),
      'Importe cargado.',
    )

    if (guardado) {
      onGuardado()
    }
  }

  return (
    <form className="formulario-panel" onSubmit={guardar}>
      <h3>Cargar importe</h3>
      <div className="formulario-grilla">
        <Campo etiqueta="Buscar producto" id="ai-buscar">
          <input
            id="ai-buscar"
            value={busqueda}
            onChange={(e) => setBusqueda(e.target.value)}
            placeholder="Nombre o código"
          />
        </Campo>
        <Campo etiqueta="Producto" id="ai-producto">
          <select
            id="ai-producto"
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
          id="ai-modalidad"
          ayuda="Una presentación y el granel del mismo producto son precios independientes."
        >
          <select
            id="ai-modalidad"
            value={modalidad}
            onChange={(e) => setModalidad(e.target.value)}
            disabled={!idProducto || presentaciones.cargando}
            required
          >
            <option value="">Elegir</option>
            {producto?.ventaGranel && <option value={GRANEL}>Granel por unidad base</option>}
            {vendibles.map((presentacion) => (
              <option key={presentacion.idPresentacion} value={presentacion.idPresentacion}>
                {presentacion.sku} · {presentacion.nombre}
              </option>
            ))}
          </select>
        </Campo>
        <Campo etiqueta="Importe" id="ai-importe" ayuda="Dos decimales. El cero es un precio válido.">
          <input
            id="ai-importe"
            type="number"
            min="0"
            step="0.01"
            value={importe}
            onChange={(e) => setImporte(e.target.value)}
            required
          />
        </Campo>
        <Campo etiqueta="Rige desde" id="ai-desde">
          <input
            id="ai-desde"
            type="datetime-local"
            value={desde}
            onChange={(e) => setDesde(e.target.value)}
            required
          />
        </Campo>
        <Campo etiqueta="Rige hasta" id="ai-hasta" ayuda="Vacío: rige hasta que otro importe lo reemplace.">
          <input id="ai-hasta" type="datetime-local" value={hasta} onChange={(e) => setHasta(e.target.value)} />
        </Campo>
      </div>
      <Mensaje error={encontrados.error || presentaciones.error} />
      <div className="acciones-formulario">
        <button type="submit" disabled={enviando}>Guardar</button>
        <button type="button" className="quiet-action" onClick={onCerrar}>Cancelar</button>
      </div>
    </form>
  )
}

function Historial({ idLista, idProducto, idPresentacion, onCerrar }) {
  const historial = useRecurso(
    () => precios.importes.historial(idLista, idProducto, idPresentacion),
    [idLista, idProducto, idPresentacion],
  )

  return (
    <div className="modal-fondo" role="presentation" onClick={onCerrar}>
      <div className="modal" role="dialog" aria-modal="true" aria-label="Historial de precios" onClick={(e) => e.stopPropagation()}>
        <h3>Historial de la modalidad</h3>
        <p className="ayuda">
          Ninguna vigencia se borra ni se reescribe. Un reemplazo termina la anterior y abre una nueva.
        </p>
        {historial.cargando ? (
          <Cargando />
        ) : (
          <Tabla
            columnas={[
              { clave: 'importe', titulo: 'Importe', render: (f) => formatearImporte(f.importe) },
              { clave: 'desde', titulo: 'Desde', render: (f) => formatearFecha(f.vigencia.desde) },
              { clave: 'hasta', titulo: 'Hasta', render: (f) => formatearFecha(f.vigencia.hasta) },
              {
                clave: 'estado',
                titulo: 'Estado',
                render: (f) => {
                  const actual = estadoVigencia(f.vigencia)
                  return <span className={claseVigencia(actual)}>{ETIQUETAS_VIGENCIA[actual]}</span>
                },
              },
            ]}
            filas={historial.datos ?? []}
            clave={(f) => f.idPrecio}
            vacio="Sin vigencias cargadas."
          />
        )}
        <div className="actions">
          <button type="button" onClick={onCerrar}>Cerrar</button>
        </div>
      </div>
    </div>
  )
}

function Faltantes({ idLista }) {
  const faltantes = useRecurso(() => precios.importes.faltantes(idLista), [idLista])

  return (
    <>
      <p className="ayuda">
        Modalidades habilitadas para la venta que no tienen importe vigente en esta lista. Un importe
        cero es un precio y por eso no aparece acá: lo que falta es la fila, no el valor.
      </p>

      <Mensaje error={faltantes.error} />

      {faltantes.cargando ? (
        <Cargando />
      ) : (
        <Tabla
          columnas={[
            { clave: 'codigo', titulo: 'Código', render: (f) => <code>{f.codigoProducto}</code> },
            { clave: 'producto', titulo: 'Producto', render: (f) => f.nombreProducto },
            {
              clave: 'modalidad',
              titulo: 'Modalidad',
              render: (f) =>
                f.esGranel ? (
                  <span className="etiqueta">granel</span>
                ) : (
                  `${f.skuPresentacion} · ${f.nombrePresentacion}`
                ),
            },
          ]}
          filas={faltantes.datos ?? []}
          clave={(f) => `${f.idProducto}-${f.idPresentacion ?? 'g'}`}
          vacio="Todas las modalidades vendibles tienen precio vigente."
        />
      )}
    </>
  )
}

function Masiva({ idLista, listaActiva, puedeAdministrar, enviando, operar, reportar }) {
  const [porcentaje, setPorcentaje] = useState('')
  const [desde, setDesde] = useState(aValorLocal())
  const [vista, setVista] = useState(null)
  const [confirmar, setConfirmar] = useState(false)

  const auditoria = useRecurso(() => precios.masivas.listar(idLista), [idLista])

  async function previsualizar(evento) {
    evento.preventDefault()

    try {
      setVista(
        await precios.masivas.vistaPrevia(idLista, {
          porcentaje: Number(porcentaje),
          desde: aInstante(desde),
        }),
      )
    } catch (fallo) {
      setVista(null)
      reportar(fallo)
    }
  }

  async function aplicar() {
    setConfirmar(false)

    const aplicado = await operar(
      () =>
        precios.masivas.aplicar(idLista, {
          porcentaje: Number(porcentaje),
          desde: aInstante(desde),
        }),
      'Actualización aplicada. Los importes anteriores quedan con su tramo cerrado.',
      auditoria.recargar,
    )

    if (aplicado) {
      setVista(null)
    }
  }

  return (
    <>
      <p className="ayuda">
        La actualización no edita importes: termina cada vigencia y abre una nueva con el importe
        actualizado. El histórico queda intacto. La vista previa no modifica nada.
      </p>

      {puedeAdministrar && listaActiva && (
        <form className="formulario-panel" onSubmit={previsualizar}>
          <h3>Vista previa</h3>
          <div className="formulario-grilla">
            <Campo etiqueta="Porcentaje" id="am-porcentaje" ayuda="Negativo para bajar. -100 deja todo en cero.">
              <input
                id="am-porcentaje"
                type="number"
                min="-100"
                max="1000"
                step="0.0001"
                value={porcentaje}
                onChange={(e) => setPorcentaje(e.target.value)}
                required
              />
            </Campo>
            <Campo etiqueta="Rige desde" id="am-desde">
              <input
                id="am-desde"
                type="datetime-local"
                value={desde}
                onChange={(e) => setDesde(e.target.value)}
                required
              />
            </Campo>
          </div>
          <div className="acciones-formulario">
            <button type="submit" disabled={enviando}>Calcular</button>
            {vista && vista.length > 0 && (
              <button type="button" onClick={() => setConfirmar(true)} disabled={enviando}>
                Confirmar y aplicar
              </button>
            )}
          </div>
        </form>
      )}

      {vista && (
        <Tabla
          columnas={[
            { clave: 'codigo', titulo: 'Código', render: (f) => <code>{f.actual.codigoProducto}</code> },
            { clave: 'producto', titulo: 'Producto', render: (f) => f.actual.nombreProducto },
            {
              clave: 'modalidad',
              titulo: 'Modalidad',
              render: (f) => f.actual.skuPresentacion ?? 'granel',
            },
            { clave: 'antes', titulo: 'Importe actual', render: (f) => formatearImporte(f.actual.importe) },
            { clave: 'despues', titulo: 'Resultante', render: (f) => formatearImporte(f.importeResultante) },
          ]}
          filas={vista}
          clave={(f) => f.actual.idPrecio}
          vacio="La lista no tiene importes vigentes para actualizar."
        />
      )}

      <h3>Actualizaciones anteriores</h3>
      <Mensaje error={auditoria.error} />
      {auditoria.cargando ? (
        <Cargando />
      ) : (
        <Tabla
          columnas={[
            { clave: 'fecha', titulo: 'Fecha', render: (f) => formatearFecha(f.fecha) },
            { clave: 'porcentaje', titulo: 'Porcentaje', render: (f) => `${f.porcentaje} %` },
            { clave: 'afectados', titulo: 'Precios afectados', render: (f) => f.preciosAfectados },
            { clave: 'usuario', titulo: 'Usuario', render: (f) => f.idUsuario },
          ]}
          filas={auditoria.datos ?? []}
          clave={(f) => f.idActualizacion}
          vacio="La lista todavía no tuvo actualizaciones masivas."
        />
      )}

      <Confirmacion
        abierto={confirmar}
        titulo="Aplicar la actualización"
        detalle={`Se van a cerrar ${vista?.length ?? 0} vigencias y abrir otras tantas con el importe actualizado. Los importes anteriores no se modifican.`}
        onConfirmar={aplicar}
        onCancelar={() => setConfirmar(false)}
      />
    </>
  )
}
