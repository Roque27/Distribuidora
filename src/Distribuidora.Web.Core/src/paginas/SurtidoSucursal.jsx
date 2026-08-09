import { useState } from 'react'
import { catalogo } from '../catalogoClient.js'
import { organizacion } from '../inventarioClient.js'
import {
  aInstante,
  aValorLocal,
  claseVigencia,
  estadoVigencia,
  ETIQUETAS_ORIGEN,
  ETIQUETAS_VIGENCIA,
  formatearFecha,
  formatearImporte,
  precios,
} from '../preciosClient.js'
import { Campo, Cargando, Confirmacion, Mensaje, Tabla } from '../components/Ui.jsx'
import { useRecurso } from '../hooks/useRecurso.js'
import { useSesion } from '../sesion.js'

const GRANEL = 'granel'
const PRODUCTO_ENTERO = 'producto'

export default function SurtidoSucursal() {
  const { puedeAdministrar } = useSesion()
  const [idSucursal, setIdSucursal] = useState('')
  const [idLista, setIdLista] = useState('')
  const [mensaje, setMensaje] = useState('')
  const [error, setError] = useState('')
  const [enviando, setEnviando] = useState(false)

  const sucursales = useRecurso(() => organizacion.sucursales(), [])
  const listas = useRecurso(() => precios.listas.listar(true), [])

  const overrides = useRecurso(
    () =>
      idSucursal && idLista
        ? precios.sucursal.precios(idSucursal, idLista)
        : Promise.resolve([]),
    [idSucursal, idLista],
  )

  const exclusiones = useRecurso(
    () => (idSucursal ? precios.sucursal.exclusiones(idSucursal) : Promise.resolve([])),
    [idSucursal],
  )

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
      setError(fallo.message)
      return false
    } finally {
      setEnviando(false)
    }
  }

  const elegida = (sucursales.datos ?? []).find(
    (sucursal) => String(sucursal.idSucursal) === idSucursal,
  )

  return (
    <section>
      <header className="pagina-encabezado">
        <div>
          <p className="eyebrow">Precios</p>
          <h2>Surtido y precios por sucursal</h2>
          <p className="ayuda">
            Toda sucursal ofrece los productos con importe global vigente. Acá se registra lo que
            decide por su cuenta: qué importes sobrescribe y qué no comercializa. Una exclusión gana
            sobre el override: un producto excluido no se ofrece aunque tenga precio propio.
          </p>
        </div>
      </header>

      <Mensaje error={error || sucursales.error || listas.error} exito={mensaje} />

      <form className="formulario-fila" onSubmit={(e) => e.preventDefault()}>
        <Campo etiqueta="Sucursal" id="ss-sucursal">
          <select id="ss-sucursal" value={idSucursal} onChange={(e) => setIdSucursal(e.target.value)}>
            <option value="">Elegir</option>
            {(sucursales.datos ?? []).map((sucursal) => (
              <option key={sucursal.idSucursal} value={sucursal.idSucursal}>
                {sucursal.codigo} · {sucursal.nombre}
              </option>
            ))}
          </select>
        </Campo>
        <Campo etiqueta="Lista" id="ss-lista" ayuda="Los overrides pertenecen a una lista.">
          <select id="ss-lista" value={idLista} onChange={(e) => setIdLista(e.target.value)}>
            <option value="">Elegir</option>
            {(listas.datos ?? []).map((lista) => (
              <option key={lista.idLista} value={lista.idLista}>
                {lista.nombre}
                {lista.esPredeterminada ? ' (predeterminada)' : ''}
              </option>
            ))}
          </select>
        </Campo>
      </form>

      {!idSucursal ? (
        <p className="status">Elegí una sucursal para ver su surtido.</p>
      ) : (
        <>
          <Cotizador idSucursal={idSucursal} idLista={idLista} nombreSucursal={elegida?.nombre} />

          <Overrides
            idSucursal={idSucursal}
            idLista={idLista}
            puedeAdministrar={puedeAdministrar}
            enviando={enviando}
            recurso={overrides}
            operar={operar}
          />

          <Exclusiones
            idSucursal={idSucursal}
            puedeAdministrar={puedeAdministrar}
            enviando={enviando}
            recurso={exclusiones}
            operar={operar}
          />
        </>
      )}
    </section>
  )
}

/**
 * Verifica qué precio aplica. Es la misma operación que consumen Web B2B y
 * Mobile, así que lo que muestra acá es exactamente lo que van a cobrar.
 */
function Cotizador({ idSucursal, idLista, nombreSucursal }) {
  const [idProducto, setIdProducto] = useState('')
  const [modalidad, setModalidad] = useState('')
  const [cantidad, setCantidad] = useState('1')
  const [resultado, setResultado] = useState(null)
  const [fallo, setFallo] = useState('')

  const productos = useRecurso(
    () => catalogo.productos.buscar({ vendible: true, estado: 'ACTIVO', tamano: 50 }),
    [],
  )

  const producto = (productos.datos?.elementos ?? []).find(
    (candidato) => String(candidato.idProducto) === idProducto,
  )

  const presentaciones = useRecurso(
    () => (idProducto ? catalogo.productos.presentaciones(idProducto) : Promise.resolve([])),
    [idProducto],
  )

  async function cotizar(evento) {
    evento.preventDefault()
    setFallo('')
    setResultado(null)

    try {
      setResultado(
        await precios.cotizaciones.subtotal({
          idSucursal,
          idLista: idLista || undefined,
          idProducto,
          idPresentacion: modalidad === GRANEL ? undefined : modalidad,
          cantidad,
        }),
      )
    } catch (error) {
      setFallo(error.message)
    }
  }

  return (
    <form className="formulario-panel" onSubmit={cotizar}>
      <h3>Verificar precio en {nombreSucursal ?? 'la sucursal'}</h3>
      <div className="formulario-grilla">
        <Campo etiqueta="Producto" id="co-producto">
          <select
            id="co-producto"
            value={idProducto}
            onChange={(e) => {
              setIdProducto(e.target.value)
              setModalidad('')
              setResultado(null)
            }}
            required
          >
            <option value="">Elegir</option>
            {(productos.datos?.elementos ?? []).map((candidato) => (
              <option key={candidato.idProducto} value={candidato.idProducto}>
                {candidato.codigo} · {candidato.nombre}
              </option>
            ))}
          </select>
        </Campo>
        <Campo etiqueta="Modalidad" id="co-modalidad">
          <select
            id="co-modalidad"
            value={modalidad}
            onChange={(e) => setModalidad(e.target.value)}
            disabled={!idProducto}
            required
          >
            <option value="">Elegir</option>
            {producto?.ventaGranel && <option value={GRANEL}>Granel por unidad base</option>}
            {(presentaciones.datos ?? [])
              .filter((presentacion) => presentacion.activo && presentacion.habilitadaVenta)
              .map((presentacion) => (
                <option key={presentacion.idPresentacion} value={presentacion.idPresentacion}>
                  {presentacion.sku} · {presentacion.nombre}
                </option>
              ))}
          </select>
        </Campo>
        <Campo
          etiqueta="Cantidad"
          id="co-cantidad"
          ayuda="El granel respeta mínimo e incremento; una presentación se vende entera."
        >
          <input
            id="co-cantidad"
            type="number"
            min="0"
            step="0.001"
            value={cantidad}
            onChange={(e) => setCantidad(e.target.value)}
            required
          />
        </Campo>
      </div>

      <Mensaje error={fallo} />

      {resultado && (
        <div className="tarjetas">
          <div className="tarjeta">
            <span className="eyebrow">Importe unitario</span>
            <strong>{formatearImporte(resultado.precio.importe)}</strong>
            <span className={resultado.precio.origen === 'Sucursal' ? 'etiqueta etiqueta-activo' : 'etiqueta'}>
              {ETIQUETAS_ORIGEN[resultado.precio.origen]}
            </span>
          </div>
          <div className="tarjeta">
            <span className="eyebrow">Subtotal</span>
            <strong>{formatearImporte(resultado.subtotal)}</strong>
            <span className="ayuda">Redondeado una sola vez sobre el subtotal.</span>
          </div>
          <div className="tarjeta">
            <span className="eyebrow">Vigencia</span>
            <strong>{formatearFecha(resultado.precio.vigencia.desde)}</strong>
            <span className="ayuda">hasta {formatearFecha(resultado.precio.vigencia.hasta)}</span>
          </div>
        </div>
      )}

      <div className="acciones-formulario">
        <button type="submit">Cotizar</button>
      </div>
    </form>
  )
}

function Overrides({ idSucursal, idLista, puedeAdministrar, enviando, recurso, operar }) {
  const [alta, setAlta] = useState(false)
  const [retiro, setRetiro] = useState(null)

  const columnas = [
    { clave: 'codigo', titulo: 'Código', render: (f) => <code>{f.codigoProducto}</code> },
    { clave: 'producto', titulo: 'Producto', render: (f) => f.nombreProducto },
    {
      clave: 'modalidad',
      titulo: 'Modalidad',
      render: (f) =>
        f.skuPresentacion ? f.skuPresentacion : <span className="etiqueta">granel</span>,
    },
    { clave: 'importe', titulo: 'Importe propio', render: (f) => formatearImporte(f.precio.importe) },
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
  ]

  if (puedeAdministrar) {
    columnas.push({
      clave: 'acciones',
      titulo: 'Acciones',
      render: (f) =>
        estadoVigencia(f.precio.vigencia) === 'Vencida' ? null : (
          <button type="button" className="quiet-action" disabled={enviando} onClick={() => setRetiro(f)}>
            Retirar
          </button>
        ),
    })
  }

  return (
    <>
      <div className="pagina-encabezado">
        <div>
          <h3>Importes propios</h3>
          <p className="ayuda">
            Sobrescriben el importe global solo en esta sucursal. Retirarlos la devuelve al global,
            sin copiar nada.
          </p>
        </div>
        {puedeAdministrar && idLista && (
          <button type="button" onClick={() => setAlta(true)} disabled={enviando}>
            Sobrescribir importe
          </button>
        )}
      </div>

      {!idLista ? (
        <p className="status">Elegí una lista para ver sus overrides.</p>
      ) : (
        <>
          {alta && (
            <AltaOverride
              idSucursal={idSucursal}
              idLista={idLista}
              enviando={enviando}
              operar={operar}
              onCerrar={() => setAlta(false)}
              onGuardado={() => {
                setAlta(false)
                recurso.recargar()
              }}
            />
          )}

          <Mensaje error={recurso.error} />

          {recurso.cargando ? (
            <Cargando />
          ) : (
            <Tabla
              columnas={columnas}
              filas={recurso.datos ?? []}
              clave={(f) => f.precio.idPrecioSucursal}
              vacio="La sucursal cotiza todo con los importes globales."
            />
          )}
        </>
      )}

      <Confirmacion
        abierto={retiro !== null}
        titulo="Retirar el importe propio"
        detalle="Desde ahora esta sucursal vuelve a cotizar con el importe global. Las demás no se tocan."
        onConfirmar={async () => {
          const objetivo = retiro
          setRetiro(null)
          await operar(
            () =>
              precios.sucursal.cerrarPrecio(
                idSucursal,
                objetivo.precio.idPrecioSucursal,
                new Date().toISOString(),
              ),
            'Importe propio retirado.',
            recurso.recargar,
          )
        }}
        onCancelar={() => setRetiro(null)}
      />
    </>
  )
}

function AltaOverride({ idSucursal, idLista, enviando, operar, onCerrar, onGuardado }) {
  const [idProducto, setIdProducto] = useState('')
  const [modalidad, setModalidad] = useState('')
  const [importe, setImporte] = useState('')
  const [desde, setDesde] = useState(aValorLocal())
  const [hasta, setHasta] = useState('')

  const productos = useRecurso(
    () => catalogo.productos.buscar({ vendible: true, estado: 'ACTIVO', tamano: 50 }),
    [],
  )

  const producto = (productos.datos?.elementos ?? []).find(
    (candidato) => String(candidato.idProducto) === idProducto,
  )

  const presentaciones = useRecurso(
    () => (idProducto ? catalogo.productos.presentaciones(idProducto) : Promise.resolve([])),
    [idProducto],
  )

  async function guardar(evento) {
    evento.preventDefault()

    const guardado = await operar(
      () =>
        precios.sucursal.registrarPrecio(idSucursal, {
          idLista: Number(idLista),
          idProducto: Number(idProducto),
          idPresentacion: modalidad === GRANEL ? null : Number(modalidad),
          importe: Number(importe),
          desde: aInstante(desde),
          hasta: aInstante(hasta),
        }),
      'Importe propio registrado.',
    )

    if (guardado) {
      onGuardado()
    }
  }

  return (
    <form className="formulario-panel" onSubmit={guardar}>
      <h3>Sobrescribir importe</h3>
      <div className="formulario-grilla">
        <Campo etiqueta="Producto" id="ov-producto">
          <select
            id="ov-producto"
            value={idProducto}
            onChange={(e) => {
              setIdProducto(e.target.value)
              setModalidad('')
            }}
            required
          >
            <option value="">Elegir</option>
            {(productos.datos?.elementos ?? []).map((candidato) => (
              <option key={candidato.idProducto} value={candidato.idProducto}>
                {candidato.codigo} · {candidato.nombre}
              </option>
            ))}
          </select>
        </Campo>
        <Campo etiqueta="Modalidad" id="ov-modalidad">
          <select
            id="ov-modalidad"
            value={modalidad}
            onChange={(e) => setModalidad(e.target.value)}
            disabled={!idProducto}
            required
          >
            <option value="">Elegir</option>
            {producto?.ventaGranel && <option value={GRANEL}>Granel por unidad base</option>}
            {(presentaciones.datos ?? [])
              .filter((presentacion) => presentacion.activo && presentacion.habilitadaVenta)
              .map((presentacion) => (
                <option key={presentacion.idPresentacion} value={presentacion.idPresentacion}>
                  {presentacion.sku} · {presentacion.nombre}
                </option>
              ))}
          </select>
        </Campo>
        <Campo etiqueta="Importe" id="ov-importe">
          <input
            id="ov-importe"
            type="number"
            min="0"
            step="0.01"
            value={importe}
            onChange={(e) => setImporte(e.target.value)}
            required
          />
        </Campo>
        <Campo etiqueta="Rige desde" id="ov-desde">
          <input
            id="ov-desde"
            type="datetime-local"
            value={desde}
            onChange={(e) => setDesde(e.target.value)}
            required
          />
        </Campo>
        <Campo etiqueta="Rige hasta" id="ov-hasta" ayuda="Vacío: hasta que se lo retire.">
          <input id="ov-hasta" type="datetime-local" value={hasta} onChange={(e) => setHasta(e.target.value)} />
        </Campo>
      </div>
      <Mensaje error={productos.error || presentaciones.error} />
      <div className="acciones-formulario">
        <button type="submit" disabled={enviando}>Guardar</button>
        <button type="button" className="quiet-action" onClick={onCerrar}>Cancelar</button>
      </div>
    </form>
  )
}

function Exclusiones({ idSucursal, puedeAdministrar, enviando, recurso, operar }) {
  const [alta, setAlta] = useState(false)
  const [reincorporar, setReincorporar] = useState(null)

  const columnas = [
    { clave: 'codigo', titulo: 'Código', render: (f) => <code>{f.codigoProducto}</code> },
    { clave: 'producto', titulo: 'Producto', render: (f) => f.nombreProducto },
    {
      clave: 'alcance',
      titulo: 'Alcance',
      render: (f) =>
        f.skuPresentacion ? (
          `${f.skuPresentacion} · ${f.nombrePresentacion}`
        ) : (
          <span className="etiqueta">producto entero</span>
        ),
    },
    { clave: 'motivo', titulo: 'Motivo', render: (f) => f.exclusion.motivo ?? '—' },
    { clave: 'fecha', titulo: 'Desde', render: (f) => formatearFecha(f.exclusion.fechaAlta) },
  ]

  if (puedeAdministrar) {
    columnas.push({
      clave: 'acciones',
      titulo: 'Acciones',
      render: (f) => (
        <button type="button" className="quiet-action" disabled={enviando} onClick={() => setReincorporar(f)}>
          Reincorporar
        </button>
      ),
    })
  }

  return (
    <>
      <div className="pagina-encabezado">
        <div>
          <h3>Exclusiones de surtido</h3>
          <p className="ayuda">
            Lo que esta sucursal no comercializa. Sin presentación, la exclusión alcanza al producto
            entero. Los pedidos anteriores no se modifican.
          </p>
        </div>
        {puedeAdministrar && (
          <button type="button" onClick={() => setAlta(true)} disabled={enviando}>
            Excluir producto
          </button>
        )}
      </div>

      {alta && (
        <AltaExclusion
          idSucursal={idSucursal}
          enviando={enviando}
          operar={operar}
          onCerrar={() => setAlta(false)}
          onGuardado={() => {
            setAlta(false)
            recurso.recargar()
          }}
        />
      )}

      <Mensaje error={recurso.error} />

      {recurso.cargando ? (
        <Cargando />
      ) : (
        <Tabla
          columnas={columnas}
          filas={recurso.datos ?? []}
          clave={(f) => `${f.exclusion.idProducto}-${f.exclusion.idPresentacion ?? 'p'}`}
          vacio="La sucursal ofrece todo el catálogo con precio vigente."
        />
      )}

      <Confirmacion
        abierto={reincorporar !== null}
        titulo="Reincorporar al surtido"
        detalle="Vuelve a ofrecerse en esta sucursal con el importe que corresponda."
        onConfirmar={async () => {
          const objetivo = reincorporar
          setReincorporar(null)
          await operar(
            () =>
              precios.sucursal.incluir(
                idSucursal,
                objetivo.exclusion.idProducto,
                objetivo.exclusion.idPresentacion ?? undefined,
              ),
            'Producto reincorporado al surtido.',
            recurso.recargar,
          )
        }}
        onCancelar={() => setReincorporar(null)}
      />
    </>
  )
}

function AltaExclusion({ idSucursal, enviando, operar, onCerrar, onGuardado }) {
  const [idProducto, setIdProducto] = useState('')
  const [alcance, setAlcance] = useState(PRODUCTO_ENTERO)
  const [motivo, setMotivo] = useState('')

  const productos = useRecurso(
    () => catalogo.productos.buscar({ vendible: true, estado: 'ACTIVO', tamano: 50 }),
    [],
  )

  const presentaciones = useRecurso(
    () => (idProducto ? catalogo.productos.presentaciones(idProducto) : Promise.resolve([])),
    [idProducto],
  )

  async function guardar(evento) {
    evento.preventDefault()

    const guardado = await operar(
      () =>
        precios.sucursal.excluir(idSucursal, {
          idProducto: Number(idProducto),
          idPresentacion: alcance === PRODUCTO_ENTERO ? null : Number(alcance),
          motivo: motivo || null,
        }),
      'Producto excluido del surtido.',
    )

    if (guardado) {
      onGuardado()
    }
  }

  return (
    <form className="formulario-panel" onSubmit={guardar}>
      <h3>Excluir del surtido</h3>
      <div className="formulario-grilla">
        <Campo etiqueta="Producto" id="ex-producto">
          <select
            id="ex-producto"
            value={idProducto}
            onChange={(e) => {
              setIdProducto(e.target.value)
              setAlcance(PRODUCTO_ENTERO)
            }}
            required
          >
            <option value="">Elegir</option>
            {(productos.datos?.elementos ?? []).map((candidato) => (
              <option key={candidato.idProducto} value={candidato.idProducto}>
                {candidato.codigo} · {candidato.nombre}
              </option>
            ))}
          </select>
        </Campo>
        <Campo
          etiqueta="Alcance"
          id="ex-alcance"
          ayuda="El producto entero, o una presentación puntual."
        >
          <select
            id="ex-alcance"
            value={alcance}
            onChange={(e) => setAlcance(e.target.value)}
            disabled={!idProducto}
          >
            <option value={PRODUCTO_ENTERO}>Producto entero</option>
            {(presentaciones.datos ?? [])
              .filter((presentacion) => presentacion.activo && presentacion.habilitadaVenta)
              .map((presentacion) => (
                <option key={presentacion.idPresentacion} value={presentacion.idPresentacion}>
                  {presentacion.sku} · {presentacion.nombre}
                </option>
              ))}
          </select>
        </Campo>
        <Campo etiqueta="Motivo" id="ex-motivo">
          <input id="ex-motivo" value={motivo} maxLength={300} onChange={(e) => setMotivo(e.target.value)} />
        </Campo>
      </div>
      <Mensaje error={productos.error || presentaciones.error} />
      <div className="acciones-formulario">
        <button type="submit" disabled={enviando}>Guardar</button>
        <button type="button" className="quiet-action" onClick={onCerrar}>Cancelar</button>
      </div>
    </form>
  )
}
