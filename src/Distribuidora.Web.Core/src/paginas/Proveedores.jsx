import { useState } from 'react'
import { compras } from '../comprasClient.js'
import { Campo, Cargando, Confirmacion, Mensaje, Tabla } from '../components/Ui.jsx'
import { useRecurso } from '../hooks/useRecurso.js'
import { useSesion } from '../sesion.js'

const VACIO = {
  razonSocial: '',
  identificacionFiscal: '',
  contactoNombre: '',
  contactoTelefono: '',
  contactoEmail: '',
}

export default function Proveedores() {
  const { puedeAdministrar } = useSesion()
  const [texto, setTexto] = useState('')
  const [soloActivos, setSoloActivos] = useState(false)
  const proveedores = useRecurso(
    () => compras.proveedores.listar({ texto, soloActivos }),
    [texto, soloActivos],
  )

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

  function abrirEdicion(proveedor) {
    setEditando(proveedor.idProveedor)
    setFormulario({
      razonSocial: proveedor.razonSocial,
      identificacionFiscal: proveedor.identificacionFiscal ?? '',
      contactoNombre: proveedor.contactoNombre ?? '',
      contactoTelefono: proveedor.contactoTelefono ?? '',
      contactoEmail: proveedor.contactoEmail ?? '',
    })
  }

  async function guardar(evento) {
    evento.preventDefault()
    setEnviando(true)
    setError('')
    setMensaje('')

    const datos = {
      razonSocial: formulario.razonSocial,
      identificacionFiscal: formulario.identificacionFiscal || null,
      contactoNombre: formulario.contactoNombre || null,
      contactoTelefono: formulario.contactoTelefono || null,
      contactoEmail: formulario.contactoEmail || null,
    }

    try {
      if (editando === 'nuevo') {
        const creado = await compras.proveedores.crear(datos)
        setMensaje(`Proveedor ${creado.codigo} registrado.`)
      } else {
        await compras.proveedores.actualizar(editando, datos)
        setMensaje('Proveedor actualizado.')
      }

      setEditando(null)
      proveedores.recargar()
    } catch (fallo) {
      setError(fallo.message)
    } finally {
      setEnviando(false)
    }
  }

  async function cambiarEstado() {
    const { proveedor, activar } = confirmacion
    setConfirmacion(null)
    setEnviando(true)
    setError('')
    setMensaje('')

    try {
      if (activar) {
        await compras.proveedores.activar(proveedor.idProveedor)
        setMensaje('Proveedor reactivado.')
      } else {
        await compras.proveedores.inactivar(proveedor.idProveedor)
        setMensaje('Proveedor inactivado. Su historial se conserva.')
      }

      proveedores.recargar()
    } catch (fallo) {
      setError(fallo.message)
    } finally {
      setEnviando(false)
    }
  }

  const columnas = [
    { clave: 'codigo', titulo: 'Código', render: (f) => <code>{f.codigo}</code> },
    { clave: 'razon', titulo: 'Razón social', render: (f) => f.razonSocial },
    { clave: 'fiscal', titulo: 'Id. fiscal', render: (f) => f.identificacionFiscal ?? '—' },
    {
      clave: 'contacto',
      titulo: 'Contacto',
      render: (f) => [f.contactoNombre, f.contactoTelefono, f.contactoEmail].filter(Boolean).join(' · ') || '—',
    },
    {
      clave: 'estado',
      titulo: 'Estado',
      render: (f) => (
        <span className={f.activo ? 'etiqueta etiqueta-activo' : 'etiqueta etiqueta-inactivo'}>
          {f.activo ? 'activo' : 'inactivo'}
        </span>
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
          <button
            type="button"
            className="quiet-action"
            disabled={enviando}
            onClick={() => setConfirmacion({ proveedor: f, activar: !f.activo })}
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
          <p className="eyebrow">Compras</p>
          <h2>Proveedores</h2>
          <p className="ayuda">
            El código interno lo asigna el sistema. Una identificación fiscal no puede pertenecer a
            dos proveedores activos; al inactivar uno, su identificación queda disponible y su
            historial se conserva.
          </p>
        </div>
        {puedeAdministrar && (
          <button type="button" onClick={abrirAlta} disabled={enviando}>
            Nuevo proveedor
          </button>
        )}
      </header>

      <Mensaje error={error || proveedores.error} exito={mensaje} />

      <form className="formulario-fila" onSubmit={(e) => e.preventDefault()}>
        <Campo etiqueta="Buscar" id="pv-texto">
          <input
            id="pv-texto"
            value={texto}
            onChange={(e) => setTexto(e.target.value)}
            placeholder="Razón social, código o identificación"
          />
        </Campo>
        <Campo etiqueta="Estado" id="pv-estado">
          <select id="pv-estado" value={soloActivos ? 'activos' : 'todos'} onChange={(e) => setSoloActivos(e.target.value === 'activos')}>
            <option value="todos">Todos</option>
            <option value="activos">Solo activos</option>
          </select>
        </Campo>
      </form>

      {editando !== null && (
        <form className="formulario-panel" onSubmit={guardar}>
          <h3>{editando === 'nuevo' ? 'Nuevo proveedor' : 'Editar proveedor'}</h3>
          <div className="formulario-grilla">
            <Campo etiqueta="Razón social o nombre" id="pv-razon">
              <input id="pv-razon" value={formulario.razonSocial} maxLength={200} onChange={(e) => setFormulario({ ...formulario, razonSocial: e.target.value })} required />
            </Campo>
            <Campo etiqueta="Identificación fiscal" id="pv-fiscal" ayuda="Opcional cuando el proveedor no la tiene.">
              <input id="pv-fiscal" value={formulario.identificacionFiscal} maxLength={50} onChange={(e) => setFormulario({ ...formulario, identificacionFiscal: e.target.value })} />
            </Campo>
            <Campo etiqueta="Contacto" id="pv-contacto">
              <input id="pv-contacto" value={formulario.contactoNombre} maxLength={150} onChange={(e) => setFormulario({ ...formulario, contactoNombre: e.target.value })} />
            </Campo>
            <Campo etiqueta="Teléfono" id="pv-telefono">
              <input id="pv-telefono" value={formulario.contactoTelefono} maxLength={50} onChange={(e) => setFormulario({ ...formulario, contactoTelefono: e.target.value })} />
            </Campo>
            <Campo etiqueta="Correo" id="pv-email">
              <input id="pv-email" type="email" value={formulario.contactoEmail} maxLength={255} onChange={(e) => setFormulario({ ...formulario, contactoEmail: e.target.value })} />
            </Campo>
          </div>
          <div className="acciones-formulario">
            <button type="submit" disabled={enviando}>Guardar</button>
            <button type="button" className="quiet-action" onClick={() => setEditando(null)}>Cancelar</button>
          </div>
        </form>
      )}

      {proveedores.cargando ? (
        <Cargando />
      ) : (
        <Tabla
          columnas={columnas}
          filas={proveedores.datos ?? []}
          clave={(f) => f.idProveedor}
          vacio="Todavía no hay proveedores registrados."
        />
      )}

      <Confirmacion
        abierto={confirmacion !== null}
        titulo={confirmacion?.activar ? 'Reactivar proveedor' : 'Inactivar proveedor'}
        detalle={
          confirmacion?.activar
            ? 'Vuelve a estar disponible para órdenes nuevas.'
            : 'Deja de estar disponible para órdenes nuevas. Sus compras anteriores no se tocan.'
        }
        onConfirmar={cambiarEstado}
        onCancelar={() => setConfirmacion(null)}
      />
    </section>
  )
}
