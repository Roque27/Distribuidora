import { useState } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { catalogo } from '../catalogoClient.js'
import { Campo, Cargando, Casilla, Mensaje, Paginacion, Tabla } from '../components/Ui.jsx'
import { useRecurso } from '../hooks/useRecurso.js'
import { useSesion } from '../sesion.js'

const TIPOS_FISICOS = [
  { valor: 'SIMPLE', titulo: 'Simple', ayuda: 'Se opera por su presentación base.' },
  { valor: 'UNITARIO_EMPAQUETADO', titulo: 'Unitario empaquetado', ayuda: 'Caja, blíster opcional y unidad. Unidad base de cantidad.' },
  { valor: 'GRANEL', titulo: 'Granel', ayuda: 'Se fracciona. Unidad base de masa o volumen.' },
]

const ALTA_VACIA = {
  codigo: '',
  nombre: '',
  idCategoria: '',
  idMarca: '',
  idUnidadBase: '',
  tipoFisico: 'SIMPLE',
  comprable: false,
  vendible: true,
  elaborable: false,
  ventaGranel: false,
  cantidadMinimaVenta: '',
  incrementoVenta: '',
}

export default function Productos() {
  const { puedeAdministrar } = useSesion()
  const [parametros, setParametros] = useSearchParams()
  const [texto, setTexto] = useState(parametros.get('texto') ?? '')
  const [alta, setAlta] = useState(null)
  const [enviando, setEnviando] = useState(false)
  const [errorAlta, setErrorAlta] = useState('')
  const [mensaje, setMensaje] = useState('')

  const estado = parametros.get('estado') ?? ''
  const numero = Number(parametros.get('numero') ?? 1)
  const busqueda = parametros.get('texto') ?? ''

  const productos = useRecurso(
    () => catalogo.productos.buscar({ texto: busqueda, estado, numero, tamano: 20 }),
    [busqueda, estado, numero],
  )
  const categorias = useRecurso(() => catalogo.categorias.listar(true))
  const marcas = useRecurso(() => catalogo.marcas.listar(true))
  const unidades = useRecurso(() => catalogo.unidades())

  function actualizarParametros(cambios) {
    const siguiente = new URLSearchParams(parametros)
    for (const [clave, valor] of Object.entries(cambios)) {
      if (valor === '' || valor === null || valor === undefined) {
        siguiente.delete(clave)
      } else {
        siguiente.set(clave, valor)
      }
    }
    setParametros(siguiente)
  }

  const unidadSeleccionada = (unidades.datos ?? []).find(
    (u) => String(u.idUnidad) === String(alta?.idUnidadBase),
  )
  const tipoMedicion = unidadSeleccionada?.codigoTipoMedicion
  const granelPosible = alta?.tipoFisico === 'GRANEL' && (tipoMedicion === 'MASA' || tipoMedicion === 'VOLUMEN')

  async function crear(evento) {
    evento.preventDefault()
    setEnviando(true)
    setErrorAlta('')
    setMensaje('')

    try {
      const creado = await catalogo.productos.crear({
        codigo: alta.codigo,
        nombre: alta.nombre,
        idCategoria: Number(alta.idCategoria),
        idMarca: alta.idMarca === '' ? null : Number(alta.idMarca),
        idUnidadBase: Number(alta.idUnidadBase),
        tipoFisico: alta.tipoFisico,
        comprable: alta.comprable,
        vendible: alta.vendible,
        elaborable: alta.elaborable,
        ventaGranel: alta.ventaGranel,
        cantidadMinimaVenta: alta.ventaGranel && alta.cantidadMinimaVenta !== '' ? Number(alta.cantidadMinimaVenta) : null,
        incrementoVenta: alta.ventaGranel && alta.incrementoVenta !== '' ? Number(alta.incrementoVenta) : null,
      })

      setMensaje(`Producto ${creado.codigo} creado en borrador. Agregá sus presentaciones para poder activarlo.`)
      setAlta(null)
      productos.recargar()
    } catch (fallo) {
      setErrorAlta(fallo.message)
    } finally {
      setEnviando(false)
    }
  }

  const columnas = [
    {
      clave: 'nombre',
      titulo: 'Producto',
      render: (fila) => <Link to={`/catalogo/productos/${fila.idProducto}`}>{fila.nombre}</Link>,
    },
    { clave: 'codigo', titulo: 'Código', render: (fila) => <code>{fila.codigo}</code> },
    { clave: 'tipo', titulo: 'Tipo físico', render: (fila) => fila.tipoFisico.replace('_', ' ').toLowerCase() },
    {
      clave: 'capacidades',
      titulo: 'Capacidades',
      render: (fila) => (
        <span className="capacidades">
          {fila.comprable && <span className="etiqueta">compra</span>}
          {fila.vendible && <span className="etiqueta">venta</span>}
          {fila.elaborable && <span className="etiqueta">elaboración</span>}
          {fila.ventaGranel && <span className="etiqueta">granel</span>}
        </span>
      ),
    },
    {
      clave: 'estado',
      titulo: 'Estado',
      render: (fila) => (
        <span className={`etiqueta etiqueta-${fila.estado.toLowerCase()}`}>{fila.estado.toLowerCase()}</span>
      ),
    },
  ]

  return (
    <section>
      <header className="pagina-encabezado">
        <div>
          <p className="eyebrow">Catálogo</p>
          <h2>Productos</h2>
        </div>
        {puedeAdministrar && (
          <button type="button" onClick={() => setAlta(alta ? null : { ...ALTA_VACIA })}>
            {alta ? 'Cerrar' : 'Nuevo producto'}
          </button>
        )}
      </header>

      <Mensaje error={productos.error || errorAlta} exito={mensaje} />

      <form
        className="formulario-fila"
        onSubmit={(e) => {
          e.preventDefault()
          actualizarParametros({ texto, numero: 1 })
        }}
      >
        <Campo etiqueta="Buscar" id="producto-texto">
          <input
            id="producto-texto"
            value={texto}
            onChange={(e) => setTexto(e.target.value)}
            placeholder="Código o nombre"
          />
        </Campo>
        <Campo etiqueta="Estado" id="producto-estado">
          <select
            id="producto-estado"
            value={estado}
            onChange={(e) => actualizarParametros({ estado: e.target.value, numero: 1 })}
          >
            <option value="">Todos</option>
            <option value="BORRADOR">Borrador</option>
            <option value="ACTIVO">Activo</option>
            <option value="INACTIVO">Inactivo</option>
          </select>
        </Campo>
        <div className="acciones-formulario">
          <button type="submit">Buscar</button>
        </div>
      </form>

      {alta && (
        <form className="formulario-panel" onSubmit={crear}>
          <h3>Nuevo producto</h3>
          <p className="ayuda">Nace en borrador. Se activa cuando su configuración esté completa.</p>

          <div className="formulario-grilla">
            <Campo etiqueta="Código" id="alta-codigo">
              <input id="alta-codigo" value={alta.codigo} onChange={(e) => setAlta({ ...alta, codigo: e.target.value })} maxLength={50} required />
            </Campo>
            <Campo etiqueta="Nombre" id="alta-nombre">
              <input id="alta-nombre" value={alta.nombre} onChange={(e) => setAlta({ ...alta, nombre: e.target.value })} maxLength={200} required />
            </Campo>
            <Campo etiqueta="Categoría" id="alta-categoria">
              <select id="alta-categoria" value={alta.idCategoria} onChange={(e) => setAlta({ ...alta, idCategoria: e.target.value })} required>
                <option value="">Elegir</option>
                {(categorias.datos ?? []).map((c) => (
                  <option key={c.idCategoria} value={c.idCategoria}>{c.nombre}</option>
                ))}
              </select>
            </Campo>
            <Campo etiqueta="Marca" id="alta-marca">
              <select id="alta-marca" value={alta.idMarca} onChange={(e) => setAlta({ ...alta, idMarca: e.target.value })}>
                <option value="">Sin marca</option>
                {(marcas.datos ?? []).map((m) => (
                  <option key={m.idMarca} value={m.idMarca}>{m.nombre}</option>
                ))}
              </select>
            </Campo>
            <Campo
              etiqueta="Tipo físico"
              id="alta-tipo"
              ayuda={TIPOS_FISICOS.find((t) => t.valor === alta.tipoFisico)?.ayuda}
            >
              <select
                id="alta-tipo"
                value={alta.tipoFisico}
                onChange={(e) => setAlta({ ...alta, tipoFisico: e.target.value, ventaGranel: false })}
              >
                {TIPOS_FISICOS.map((t) => (
                  <option key={t.valor} value={t.valor}>{t.titulo}</option>
                ))}
              </select>
            </Campo>
            <Campo
              etiqueta="Unidad base"
              id="alta-unidad"
              ayuda={unidadSeleccionada ? `Tipo de medición: ${tipoMedicion.toLowerCase()}` : 'Define cómo se mide el stock.'}
            >
              <select id="alta-unidad" value={alta.idUnidadBase} onChange={(e) => setAlta({ ...alta, idUnidadBase: e.target.value })} required>
                <option value="">Elegir</option>
                {(unidades.datos ?? []).map((u) => (
                  <option key={u.idUnidad} value={u.idUnidad}>{u.nombre} ({u.simbolo})</option>
                ))}
              </select>
            </Campo>
          </div>

          <fieldset className="capacidades-grupo">
            <legend>Capacidades operativas</legend>
            <Casilla etiqueta="Se compra" id="alta-comprable" checked={alta.comprable} onChange={(v) => setAlta({ ...alta, comprable: v })} />
            <Casilla etiqueta="Se vende" id="alta-vendible" checked={alta.vendible} onChange={(v) => setAlta({ ...alta, vendible: v })} />
            <Casilla etiqueta="Se elabora" id="alta-elaborable" checked={alta.elaborable} onChange={(v) => setAlta({ ...alta, elaborable: v })} />
          </fieldset>

          {alta.tipoFisico === 'GRANEL' && (
            <fieldset className="capacidades-grupo">
              <legend>Venta a granel</legend>
              <Casilla
                etiqueta="Vender cantidad variable"
                id="alta-granel"
                checked={alta.ventaGranel}
                onChange={(v) => setAlta({ ...alta, ventaGranel: v })}
                disabled={!granelPosible}
              />
              {!granelPosible && alta.idUnidadBase !== '' && (
                <p className="ayuda">La venta a granel exige una unidad base de masa o volumen.</p>
              )}
              {alta.ventaGranel && (
                <div className="formulario-grilla">
                  <Campo etiqueta="Cantidad mínima" id="alta-minimo">
                    <input id="alta-minimo" type="number" step="0.001" min="0" value={alta.cantidadMinimaVenta} onChange={(e) => setAlta({ ...alta, cantidadMinimaVenta: e.target.value })} required />
                  </Campo>
                  <Campo etiqueta="Incremento" id="alta-incremento" ayuda="Una cantidad fuera del incremento se rechaza, no se redondea.">
                    <input id="alta-incremento" type="number" step="0.001" min="0" value={alta.incrementoVenta} onChange={(e) => setAlta({ ...alta, incrementoVenta: e.target.value })} required />
                  </Campo>
                </div>
              )}
            </fieldset>
          )}

          <div className="acciones-formulario">
            <button type="submit" disabled={enviando}>Crear en borrador</button>
            <button type="button" className="quiet-action" onClick={() => setAlta(null)}>Cancelar</button>
          </div>
        </form>
      )}

      {productos.cargando ? (
        <Cargando />
      ) : (
        <>
          <Tabla columnas={columnas} filas={productos.datos?.elementos ?? []} clave={(f) => f.idProducto} />
          <Paginacion pagina={productos.datos} onCambiar={(n) => actualizarParametros({ numero: n })} />
        </>
      )}
    </section>
  )
}
