import { useState } from 'react'
import { Link } from 'react-router-dom'
import { precios } from '../preciosClient.js'
import { Campo, Cargando, Confirmacion, Mensaje, Tabla } from '../components/Ui.jsx'
import { useRecurso } from '../hooks/useRecurso.js'
import { useSesion } from '../sesion.js'

const VACIO = { codigo: '', nombre: '' }

export default function ListasPrecios() {
  const { puedeAdministrar } = useSesion()
  const [soloActivas, setSoloActivas] = useState(false)
  const listas = useRecurso(() => precios.listas.listar(soloActivas), [soloActivas])

  const [editando, setEditando] = useState(null)
  const [formulario, setFormulario] = useState(VACIO)
  const [confirmacion, setConfirmacion] = useState(null)
  const [mensaje, setMensaje] = useState('')
  const [error, setError] = useState('')
  const [enviando, setEnviando] = useState(false)

  function abrirAlta() {
    setEditando('nuevo')
    setFormulario(VACIO)
  }

  function abrirEdicion(lista) {
    setEditando(lista.idLista)
    setFormulario({ codigo: lista.codigo, nombre: lista.nombre })
  }

  async function operar(accion, textoExito) {
    setEnviando(true)
    setError('')
    setMensaje('')

    try {
      await accion()
      setMensaje(textoExito)
      listas.recargar()
    } catch (fallo) {
      setError(fallo.message)
    } finally {
      setEnviando(false)
    }
  }

  async function guardar(evento) {
    evento.preventDefault()
    const datos = { codigo: formulario.codigo, nombre: formulario.nombre }
    const esAlta = editando === 'nuevo'

    await operar(
      () => (esAlta ? precios.listas.crear(datos) : precios.listas.actualizar(editando, datos)),
      esAlta ? 'Lista creada.' : 'Lista actualizada.',
    )

    setEditando(null)
  }

  async function resolverConfirmacion() {
    const { lista, accion } = confirmacion
    setConfirmacion(null)

    if (accion === 'predeterminada') {
      await operar(
        () => precios.listas.marcarPredeterminada(lista.idLista),
        `${lista.nombre} es la lista predeterminada.`,
      )
      return
    }

    const activar = accion === 'activar'
    await operar(
      () => (activar ? precios.listas.activar(lista.idLista) : precios.listas.inactivar(lista.idLista)),
      activar ? 'Lista reactivada.' : 'Lista inactivada. Sus precios se conservan.',
    )
  }

  const columnas = [
    { clave: 'codigo', titulo: 'Código', render: (f) => <code>{f.codigo}</code> },
    {
      clave: 'nombre',
      titulo: 'Nombre',
      render: (f) => <Link to={`/precios/listas/${f.idLista}`}>{f.nombre}</Link>,
    },
    {
      clave: 'estado',
      titulo: 'Estado',
      render: (f) => (
        <div className="acciones-fila">
          <span className={f.activo ? 'etiqueta etiqueta-activo' : 'etiqueta etiqueta-inactivo'}>
            {f.activo ? 'activa' : 'inactiva'}
          </span>
          {f.esPredeterminada && <span className="etiqueta">predeterminada</span>}
        </div>
      ),
    },
  ]

  if (puedeAdministrar) {
    columnas.push({
      clave: 'acciones',
      titulo: 'Acciones',
      render: (f) => (
        <div className="acciones-fila">
          <button type="button" className="quiet-action" onClick={() => abrirEdicion(f)} disabled={enviando}>
            Editar
          </button>
          {f.activo && !f.esPredeterminada && (
            <button
              type="button"
              className="quiet-action"
              disabled={enviando}
              onClick={() => setConfirmacion({ lista: f, accion: 'predeterminada' })}
            >
              Marcar predeterminada
            </button>
          )}
          <button
            type="button"
            className="quiet-action"
            disabled={enviando}
            onClick={() => setConfirmacion({ lista: f, accion: f.activo ? 'inactivar' : 'activar' })}
          >
            {f.activo ? 'Inactivar' : 'Reactivar'}
          </button>
        </div>
      ),
    })
  }

  return (
    <section>
      <header className="pagina-encabezado">
        <div>
          <p className="eyebrow">Precios</p>
          <h2>Listas de precios</h2>
          <p className="ayuda">
            Una lista agrupa importes por producto y modalidad de venta. Solo puede haber una lista
            predeterminada activa: es la que se usa para cotizar cuando no se informa otra.
            Inactivar una lista no toca sus precios.
          </p>
        </div>
        {puedeAdministrar && (
          <button type="button" onClick={abrirAlta} disabled={enviando}>
            Nueva lista
          </button>
        )}
      </header>

      <Mensaje error={error || listas.error} exito={mensaje} />

      <form className="formulario-fila" onSubmit={(e) => e.preventDefault()}>
        <Campo etiqueta="Estado" id="lp-estado">
          <select
            id="lp-estado"
            value={soloActivas ? 'activas' : 'todas'}
            onChange={(e) => setSoloActivas(e.target.value === 'activas')}
          >
            <option value="todas">Todas</option>
            <option value="activas">Solo activas</option>
          </select>
        </Campo>
      </form>

      {editando !== null && (
        <form className="formulario-panel" onSubmit={guardar}>
          <h3>{editando === 'nuevo' ? 'Nueva lista' : 'Editar lista'}</h3>
          <div className="formulario-grilla">
            <Campo etiqueta="Código" id="lp-codigo" ayuda="Único en toda la instalación.">
              <input
                id="lp-codigo"
                value={formulario.codigo}
                maxLength={50}
                onChange={(e) => setFormulario({ ...formulario, codigo: e.target.value })}
                required
              />
            </Campo>
            <Campo etiqueta="Nombre" id="lp-nombre">
              <input
                id="lp-nombre"
                value={formulario.nombre}
                maxLength={150}
                onChange={(e) => setFormulario({ ...formulario, nombre: e.target.value })}
                required
              />
            </Campo>
          </div>
          <div className="acciones-formulario">
            <button type="submit" disabled={enviando}>Guardar</button>
            <button type="button" className="quiet-action" onClick={() => setEditando(null)}>
              Cancelar
            </button>
          </div>
        </form>
      )}

      {listas.cargando ? (
        <Cargando />
      ) : (
        <Tabla
          columnas={columnas}
          filas={listas.datos ?? []}
          clave={(f) => f.idLista}
          vacio="Todavía no hay listas de precios."
        />
      )}

      <Confirmacion
        abierto={confirmacion !== null}
        titulo={
          confirmacion?.accion === 'predeterminada'
            ? 'Marcar como predeterminada'
            : confirmacion?.accion === 'activar'
              ? 'Reactivar lista'
              : 'Inactivar lista'
        }
        detalle={
          confirmacion?.accion === 'predeterminada'
            ? 'La lista que hoy es predeterminada deja de serlo. Solo puede haber una.'
            : confirmacion?.accion === 'activar'
              ? 'Vuelve a estar disponible para cargar precios y cotizar.'
              : 'Deja de cotizar y no admite precios nuevos. Los importes cargados se conservan.'
        }
        onConfirmar={resolverConfirmacion}
        onCancelar={() => setConfirmacion(null)}
      />
    </section>
  )
}
