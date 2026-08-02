import { useState } from 'react'
import { catalogo } from '../catalogoClient.js'
import { Campo, Cargando, Confirmacion, Mensaje, Tabla } from '../components/Ui.jsx'
import { useRecurso } from '../hooks/useRecurso.js'
import { useSesion } from '../sesion.js'

const VACIO = { codigo: '', nombre: '' }

export default function Marcas() {
  const { puedeAdministrar } = useSesion()
  const { datos, cargando, error, recargar } = useRecurso(() => catalogo.marcas.listar(false))
  const [formulario, setFormulario] = useState(VACIO)
  const [editando, setEditando] = useState(null)
  const [mensaje, setMensaje] = useState('')
  const [errorAccion, setErrorAccion] = useState('')
  const [enviando, setEnviando] = useState(false)
  const [confirmacion, setConfirmacion] = useState(null)

  function limpiar() {
    setFormulario(VACIO)
    setEditando(null)
  }

  async function guardar(evento) {
    evento.preventDefault()
    setEnviando(true)
    setErrorAccion('')
    setMensaje('')

    try {
      if (editando) {
        await catalogo.marcas.actualizar(editando, formulario)
        setMensaje('Marca actualizada.')
      } else {
        await catalogo.marcas.crear(formulario)
        setMensaje('Marca creada.')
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
    const { marca } = confirmacion
    setConfirmacion(null)
    setErrorAccion('')
    setMensaje('')

    try {
      if (marca.activo) {
        await catalogo.marcas.inactivar(marca.idMarca)
        setMensaje('Marca inactivada. Los productos que la usan no cambian.')
      } else {
        await catalogo.marcas.activar(marca.idMarca)
        setMensaje('Marca activada.')
      }

      recargar()
    } catch (fallo) {
      setErrorAccion(fallo.message)
    }
  }

  const columnas = [
    { clave: 'nombre', titulo: 'Marca', render: (fila) => fila.nombre },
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
              setEditando(fila.idMarca)
              setFormulario({ codigo: fila.codigo, nombre: fila.nombre })
            }}
          >
            Editar
          </button>
          <button type="button" className="quiet-action" onClick={() => setConfirmacion({ marca: fila })}>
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
          <h2>Marcas</h2>
          <p className="ayuda">Una marca inactiva no se asigna a productos nuevos y no altera los documentos históricos.</p>
        </div>
      </header>

      <Mensaje error={error || errorAccion} exito={mensaje} />

      {puedeAdministrar && (
        <form className="formulario-fila" onSubmit={guardar}>
          <Campo etiqueta="Código" id="marca-codigo">
            <input
              id="marca-codigo"
              value={formulario.codigo}
              onChange={(e) => setFormulario({ ...formulario, codigo: e.target.value })}
              maxLength={50}
              required
            />
          </Campo>
          <Campo etiqueta="Nombre" id="marca-nombre">
            <input
              id="marca-nombre"
              value={formulario.nombre}
              onChange={(e) => setFormulario({ ...formulario, nombre: e.target.value })}
              maxLength={100}
              required
            />
          </Campo>
          <div className="acciones-formulario">
            <button type="submit" disabled={enviando}>{editando ? 'Guardar' : 'Crear'}</button>
            {editando && <button type="button" className="quiet-action" onClick={limpiar}>Cancelar</button>}
          </div>
        </form>
      )}

      {cargando ? <Cargando /> : <Tabla columnas={columnas} filas={datos ?? []} clave={(f) => f.idMarca} />}

      <Confirmacion
        abierto={confirmacion !== null}
        titulo={confirmacion?.marca.activo ? 'Inactivar marca' : 'Activar marca'}
        detalle={
          confirmacion?.marca.activo
            ? 'Dejará de ofrecerse para productos nuevos.'
            : 'Volverá a estar disponible.'
        }
        onConfirmar={cambiarEstado}
        onCancelar={() => setConfirmacion(null)}
      />
    </section>
  )
}
