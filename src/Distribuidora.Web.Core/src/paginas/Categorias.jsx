import { useMemo, useState } from 'react'
import { catalogo } from '../catalogoClient.js'
import { Campo, Cargando, Confirmacion, Mensaje, Tabla } from '../components/Ui.jsx'
import { useRecurso } from '../hooks/useRecurso.js'
import { useSesion } from '../sesion.js'

const VACIO = { codigo: '', nombre: '', idCategoriaPadre: '' }

/**
 * Ordena las categorías como árbol. La API las devuelve planas con su padre,
 * así que la jerarquía se arma acá para mostrarla con sangría.
 */
function ordenarJerarquia(categorias) {
  const porPadre = new Map()
  for (const categoria of categorias) {
    const clave = categoria.idCategoriaPadre ?? 0
    if (!porPadre.has(clave)) {
      porPadre.set(clave, [])
    }
    porPadre.get(clave).push(categoria)
  }

  const conocidas = new Set(categorias.map((c) => c.idCategoria))
  const resultado = []

  function recorrer(clave, nivel) {
    for (const categoria of porPadre.get(clave) ?? []) {
      resultado.push({ ...categoria, nivel })
      recorrer(categoria.idCategoria, nivel + 1)
    }
  }

  recorrer(0, 0)

  // Una categoría cuyo padre está fuera del listado no debe desaparecer.
  for (const categoria of categorias) {
    if (categoria.idCategoriaPadre && !conocidas.has(categoria.idCategoriaPadre)) {
      resultado.push({ ...categoria, nivel: 0 })
    }
  }

  return resultado
}

export default function Categorias() {
  const { puedeAdministrar } = useSesion()
  const { datos, cargando, error, recargar } = useRecurso(() => catalogo.categorias.listar(false))
  const [formulario, setFormulario] = useState(VACIO)
  const [editando, setEditando] = useState(null)
  const [mensaje, setMensaje] = useState('')
  const [errorAccion, setErrorAccion] = useState('')
  const [enviando, setEnviando] = useState(false)
  const [confirmacion, setConfirmacion] = useState(null)

  const categorias = useMemo(() => ordenarJerarquia(datos ?? []), [datos])

  function limpiar() {
    setFormulario(VACIO)
    setEditando(null)
  }

  async function guardar(evento) {
    evento.preventDefault()
    setEnviando(true)
    setErrorAccion('')
    setMensaje('')

    const cuerpo = {
      codigo: formulario.codigo,
      nombre: formulario.nombre,
      idCategoriaPadre: formulario.idCategoriaPadre === '' ? null : Number(formulario.idCategoriaPadre),
    }

    try {
      if (editando) {
        await catalogo.categorias.actualizar(editando, cuerpo)
        setMensaje('Categoría actualizada.')
      } else {
        await catalogo.categorias.crear(cuerpo)
        setMensaje('Categoría creada.')
      }

      limpiar()
      recargar()
    } catch (fallo) {
      setErrorAccion(fallo.message)
    } finally {
      setEnviando(false)
    }
  }

  async function cambiarEstado() {
    const { categoria } = confirmacion
    setConfirmacion(null)
    setErrorAccion('')
    setMensaje('')

    try {
      if (categoria.activo) {
        await catalogo.categorias.inactivar(categoria.idCategoria)
        setMensaje('Categoría inactivada. Sigue visible en el historial.')
      } else {
        await catalogo.categorias.activar(categoria.idCategoria)
        setMensaje('Categoría activada.')
      }

      recargar()
    } catch (fallo) {
      setErrorAccion(fallo.message)
    }
  }

  const columnas = [
    {
      clave: 'nombre',
      titulo: 'Categoría',
      render: (fila) => (
        <span style={{ paddingLeft: `${fila.nivel * 1.25}rem` }}>
          {fila.nivel > 0 && <span className="jerarquia-guia">└ </span>}
          {fila.nombre}
        </span>
      ),
    },
    { clave: 'codigo', titulo: 'Código', render: (fila) => <code>{fila.codigo}</code> },
    {
      clave: 'estado',
      titulo: 'Estado',
      render: (fila) => (
        <span className={fila.activo ? 'etiqueta etiqueta-activo' : 'etiqueta'}>
          {fila.activo ? 'Activa' : 'Inactiva'}
        </span>
      ),
    },
  ]

  if (puedeAdministrar) {
    columnas.push({
      clave: 'acciones',
      titulo: 'Acciones',
      render: (fila) => (
        <div className="acciones-fila">
          <button
            type="button"
            className="quiet-action"
            onClick={() => {
              setEditando(fila.idCategoria)
              setFormulario({
                codigo: fila.codigo,
                nombre: fila.nombre,
                idCategoriaPadre: fila.idCategoriaPadre ?? '',
              })
            }}
          >
            Editar
          </button>
          <button
            type="button"
            className="quiet-action"
            onClick={() => setConfirmacion({ categoria: fila })}
          >
            {fila.activo ? 'Inactivar' : 'Activar'}
          </button>
        </div>
      ),
    })
  }

  return (
    <section>
      <header className="pagina-encabezado">
        <div>
          <p className="eyebrow">Catálogo</p>
          <h2>Categorías</h2>
          <p className="ayuda">La jerarquía no admite ciclos: una categoría no puede colgar de su propia descendiente.</p>
        </div>
      </header>

      <Mensaje error={error || errorAccion} exito={mensaje} />

      {puedeAdministrar && (
        <form className="formulario-fila" onSubmit={guardar}>
          <Campo etiqueta="Código" id="categoria-codigo">
            <input
              id="categoria-codigo"
              value={formulario.codigo}
              onChange={(e) => setFormulario({ ...formulario, codigo: e.target.value })}
              maxLength={50}
              required
            />
          </Campo>
          <Campo etiqueta="Nombre" id="categoria-nombre">
            <input
              id="categoria-nombre"
              value={formulario.nombre}
              onChange={(e) => setFormulario({ ...formulario, nombre: e.target.value })}
              maxLength={100}
              required
            />
          </Campo>
          <Campo etiqueta="Categoría superior" id="categoria-padre">
            <select
              id="categoria-padre"
              value={formulario.idCategoriaPadre}
              onChange={(e) => setFormulario({ ...formulario, idCategoriaPadre: e.target.value })}
            >
              <option value="">Sin categoría superior</option>
              {(datos ?? [])
                .filter((c) => c.activo && c.idCategoria !== editando)
                .map((c) => (
                  <option key={c.idCategoria} value={c.idCategoria}>{c.nombre}</option>
                ))}
            </select>
          </Campo>
          <div className="acciones-formulario">
            <button type="submit" disabled={enviando}>{editando ? 'Guardar' : 'Crear'}</button>
            {editando && (
              <button type="button" className="quiet-action" onClick={limpiar}>Cancelar</button>
            )}
          </div>
        </form>
      )}

      {cargando ? <Cargando /> : <Tabla columnas={columnas} filas={categorias} clave={(f) => f.idCategoria} />}

      <Confirmacion
        abierto={confirmacion !== null}
        titulo={confirmacion?.categoria.activo ? 'Inactivar categoría' : 'Activar categoría'}
        detalle={
          confirmacion?.categoria.activo
            ? 'No podrá asignarse a productos nuevos. Los existentes conservan su referencia.'
            : 'Volverá a estar disponible para productos nuevos.'
        }
        onConfirmar={cambiarEstado}
        onCancelar={() => setConfirmacion(null)}
      />
    </section>
  )
}
