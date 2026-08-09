import { useState } from 'react'
import { organizacion } from '../inventarioClient.js'
import { ETIQUETAS_EVENTO, formatearFecha, usuarios } from '../usuariosClient.js'
import { Campo, Cargando, Confirmacion, Mensaje, Paginacion, Tabla } from '../components/Ui.jsx'
import { useRecurso } from '../hooks/useRecurso.js'
import { useSesion } from '../sesion.js'

const VACIO = { nombreUsuario: '', email: '', nombre: '', apellido: '', codigoRol: '' }

export default function Usuarios() {
  const { user } = useSesion()
  const [texto, setTexto] = useState('')
  const [codigoRol, setCodigoRol] = useState('')
  const [activo, setActivo] = useState('')
  const [numero, setNumero] = useState(1)

  const pagina = useRecurso(
    () => usuarios.buscar({ texto, codigoRol, activo, numero, tamano: 25 }),
    [texto, codigoRol, activo, numero],
  )
  const roles = useRecurso(() => usuarios.roles(), [])

  const [editando, setEditando] = useState(null)
  const [formulario, setFormulario] = useState(VACIO)
  const [confirmacion, setConfirmacion] = useState(null)
  const [credencial, setCredencial] = useState(null)
  const [detalle, setDetalle] = useState(null)
  const [mensaje, setMensaje] = useState('')
  const [error, setError] = useState('')
  const [enviando, setEnviando] = useState(false)

  const activos = (roles.datos ?? []).filter((rol) => rol.activo)

  async function operar(accion, textoExito) {
    setEnviando(true)
    setError('')
    setMensaje('')

    try {
      const resultado = await accion()
      setMensaje(textoExito)
      pagina.recargar()
      return resultado ?? true
    } catch (fallo) {
      setError(fallo.message)
      return null
    } finally {
      setEnviando(false)
    }
  }

  async function guardar(evento) {
    evento.preventDefault()
    const datos = {
      nombreUsuario: formulario.nombreUsuario,
      email: formulario.email,
      nombre: formulario.nombre || null,
      apellido: formulario.apellido || null,
      codigoRol: formulario.codigoRol,
    }

    const guardado = await operar(
      () => (editando === 'nuevo' ? usuarios.crear(datos) : usuarios.actualizar(editando, datos)),
      editando === 'nuevo'
        ? 'Usuario creado. Todavía no tiene credencial: generale una para que pueda entrar.'
        : 'Usuario actualizado.',
    )

    if (guardado) {
      setEditando(null)
    }
  }

  async function resolverConfirmacion() {
    const { usuario, accion } = confirmacion
    setConfirmacion(null)

    if (accion === 'credencial') {
      const generada = await operar(
        () => usuarios.generarCredencial(usuario.idUsuario),
        'Credencial generada.',
      )

      if (generada) {
        setCredencial(generada)
      }

      return
    }

    const activar = accion === 'activar'
    await operar(
      () => (activar ? usuarios.reactivar(usuario.idUsuario) : usuarios.inactivar(usuario.idUsuario)),
      activar
        ? 'Usuario reactivado. Necesita una credencial nueva antes de operar.'
        : 'Usuario inactivado. Sus sesiones se cerraron y su historial se conserva.',
    )
  }

  const columnas = [
    { clave: 'usuario', titulo: 'Usuario', render: (f) => <code>{f.nombreUsuario}</code> },
    {
      clave: 'nombre',
      titulo: 'Nombre',
      render: (f) => [f.nombre, f.apellido].filter(Boolean).join(' ') || '—',
    },
    { clave: 'email', titulo: 'Email', render: (f) => f.email },
    { clave: 'rol', titulo: 'Rol', render: (f) => <span className="etiqueta">{f.codigoRol}</span> },
    {
      clave: 'credencial',
      titulo: 'Credencial',
      render: (f) => {
        if (!f.tieneCredencial) {
          return <span className="etiqueta etiqueta-inactivo">sin credencial</span>
        }

        return f.credencialPendiente ? (
          <span className="etiqueta etiqueta-borrador">temporal, vence {formatearFecha(f.credencialExpira)}</span>
        ) : (
          <span className="etiqueta etiqueta-activo">definitiva</span>
        )
      },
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
    {
      clave: 'acciones',
      titulo: 'Acciones',
      render: (f) => (
        <div className="acciones-fila">
          <button type="button" className="quiet-action" onClick={() => setDetalle(f)} disabled={enviando}>
            Detalle
          </button>
          <button
            type="button"
            className="quiet-action"
            disabled={enviando}
            onClick={() => {
              setEditando(f.idUsuario)
              setFormulario({
                nombreUsuario: f.nombreUsuario,
                email: f.email,
                nombre: f.nombre ?? '',
                apellido: f.apellido ?? '',
                codigoRol: f.codigoRol,
              })
            }}
          >
            Editar
          </button>
          {f.activo && (
            <button
              type="button"
              className="quiet-action"
              disabled={enviando}
              onClick={() => setConfirmacion({ usuario: f, accion: 'credencial' })}
            >
              {f.tieneCredencial ? 'Resetear password' : 'Generar credencial'}
            </button>
          )}
          <button
            type="button"
            className="quiet-action"
            disabled={enviando || f.idUsuario === user.idUsuario}
            onClick={() => setConfirmacion({ usuario: f, accion: f.activo ? 'inactivar' : 'activar' })}
          >
            {f.activo ? 'Inactivar' : 'Reactivar'}
          </button>
        </div>
      ),
    },
  ]

  return (
    <section>
      <header className="pagina-encabezado">
        <div>
          <p className="eyebrow">Administración</p>
          <h2>Usuarios internos</h2>
          <p className="ayuda">
            El alta no define password. La credencial inicial es temporal, se muestra una sola vez y
            obliga a cambiarla en el primer acceso. Resetear un password cierra todas las sesiones
            de esa persona.
          </p>
        </div>
        <button
          type="button"
          disabled={enviando}
          onClick={() => {
            setEditando('nuevo')
            setFormulario({ ...VACIO, codigoRol: activos[0]?.codigo ?? '' })
          }}
        >
          Nuevo usuario
        </button>
      </header>

      <Mensaje error={error || pagina.error || roles.error} exito={mensaje} />

      <form className="formulario-fila" onSubmit={(e) => e.preventDefault()}>
        <Campo etiqueta="Buscar" id="us-texto">
          <input
            id="us-texto"
            value={texto}
            onChange={(e) => {
              setTexto(e.target.value)
              setNumero(1)
            }}
            placeholder="Usuario, email o nombre"
          />
        </Campo>
        <Campo etiqueta="Rol" id="us-rol">
          <select
            id="us-rol"
            value={codigoRol}
            onChange={(e) => {
              setCodigoRol(e.target.value)
              setNumero(1)
            }}
          >
            <option value="">Todos</option>
            {(roles.datos ?? []).map((rol) => (
              <option key={rol.idRol} value={rol.codigo}>{rol.nombre}</option>
            ))}
          </select>
        </Campo>
        <Campo etiqueta="Estado" id="us-estado">
          <select
            id="us-estado"
            value={activo}
            onChange={(e) => {
              setActivo(e.target.value)
              setNumero(1)
            }}
          >
            <option value="">Todos</option>
            <option value="true">Activos</option>
            <option value="false">Inactivos</option>
          </select>
        </Campo>
      </form>

      {editando !== null && (
        <form className="formulario-panel" onSubmit={guardar}>
          <h3>{editando === 'nuevo' ? 'Nuevo usuario' : 'Editar usuario'}</h3>
          <div className="formulario-grilla">
            <Campo
              etiqueta="Nombre de usuario"
              id="us-nombre-usuario"
              ayuda={editando === 'nuevo' ? 'No se puede cambiar después.' : 'No se puede cambiar.'}
            >
              <input
                id="us-nombre-usuario"
                value={formulario.nombreUsuario}
                maxLength={100}
                disabled={editando !== 'nuevo'}
                onChange={(e) => setFormulario({ ...formulario, nombreUsuario: e.target.value })}
                required
              />
            </Campo>
            <Campo etiqueta="Email" id="us-email">
              <input
                id="us-email"
                type="email"
                value={formulario.email}
                maxLength={255}
                onChange={(e) => setFormulario({ ...formulario, email: e.target.value })}
                required
              />
            </Campo>
            <Campo etiqueta="Nombre" id="us-nombre">
              <input
                id="us-nombre"
                value={formulario.nombre}
                maxLength={100}
                onChange={(e) => setFormulario({ ...formulario, nombre: e.target.value })}
              />
            </Campo>
            <Campo etiqueta="Apellido" id="us-apellido">
              <input
                id="us-apellido"
                value={formulario.apellido}
                maxLength={100}
                onChange={(e) => setFormulario({ ...formulario, apellido: e.target.value })}
              />
            </Campo>
            {editando === 'nuevo' && (
              <Campo etiqueta="Rol" id="us-rol-alta">
                <select
                  id="us-rol-alta"
                  value={formulario.codigoRol}
                  onChange={(e) => setFormulario({ ...formulario, codigoRol: e.target.value })}
                  required
                >
                  {activos.map((rol) => (
                    <option key={rol.idRol} value={rol.codigo}>{rol.nombre}</option>
                  ))}
                </select>
              </Campo>
            )}
          </div>
          <div className="acciones-formulario">
            <button type="submit" disabled={enviando}>Guardar</button>
            <button type="button" className="quiet-action" onClick={() => setEditando(null)}>Cancelar</button>
          </div>
        </form>
      )}

      {pagina.cargando ? (
        <Cargando />
      ) : (
        <>
          <Tabla
            columnas={columnas}
            filas={pagina.datos?.elementos ?? []}
            clave={(f) => f.idUsuario}
            vacio="No hay usuarios para ese filtro."
          />
          <Paginacion pagina={pagina.datos} onCambiar={setNumero} />
        </>
      )}

      {detalle && (
        <Detalle
          usuario={detalle}
          roles={activos}
          enviando={enviando}
          operar={operar}
          onCerrar={() => setDetalle(null)}
        />
      )}

      {credencial && <AvisoCredencial credencial={credencial} onCerrar={() => setCredencial(null)} />}

      <Confirmacion
        abierto={confirmacion !== null}
        titulo={
          confirmacion?.accion === 'credencial'
            ? confirmacion.usuario.tieneCredencial
              ? 'Resetear el password'
              : 'Generar la credencial inicial'
            : confirmacion?.accion === 'activar'
              ? 'Reactivar usuario'
              : 'Inactivar usuario'
        }
        detalle={
          confirmacion?.accion === 'credencial'
            ? `${confirmacion.usuario.nombreUsuario}: se genera un password temporal, se muestra una sola vez y se cierran todas sus sesiones.`
            : confirmacion?.accion === 'activar'
              ? `${confirmacion?.usuario.nombreUsuario} vuelve a estar activo, pero necesita una credencial nueva antes de operar.`
              : `${confirmacion?.usuario.nombreUsuario} deja de poder entrar y sus sesiones se cierran. Sus documentos anteriores no se tocan.`
        }
        onConfirmar={resolverConfirmacion}
        onCancelar={() => setConfirmacion(null)}
      />
    </section>
  )
}

/**
 * El password temporal se muestra una sola vez. No se puede volver a consultar
 * porque el servidor solo guardó su hash, y la pantalla tiene que decirlo antes
 * de que alguien cierre el aviso dando por hecho que lo va a encontrar después.
 */
function AvisoCredencial({ credencial, onCerrar }) {
  const [copiado, setCopiado] = useState(false)

  return (
    <div className="modal-fondo" role="presentation" onClick={onCerrar}>
      <div className="modal" role="dialog" aria-modal="true" aria-label="Credencial temporal" onClick={(e) => e.stopPropagation()}>
        <h3>Password temporal de {credencial.nombreUsuario}</h3>
        <p className="form-error" role="alert">
          Esta es la única vez que se muestra. No se guarda en ningún lado y no se puede recuperar:
          si se pierde, hay que generar otro.
        </p>
        <p><code style={{ fontSize: '1.4em', letterSpacing: '0.08em' }}>{credencial.passwordTemporal}</code></p>
        <p className="ayuda">
          Vence el {formatearFecha(credencial.expira)}. Quien lo reciba tiene que cambiarlo la
          primera vez que entre.
        </p>
        <div className="actions">
          <button
            type="button"
            onClick={async () => {
              await navigator.clipboard?.writeText(credencial.passwordTemporal)
              setCopiado(true)
            }}
          >
            {copiado ? 'Copiado' : 'Copiar'}
          </button>
          <button type="button" className="quiet-action" onClick={onCerrar}>Ya lo guardé</button>
        </div>
      </div>
    </div>
  )
}

function Detalle({ usuario, roles, enviando, operar, onCerrar }) {
  const [rol, setRol] = useState(usuario.codigoRol)

  const eventos = useRecurso(() => usuarios.eventos(usuario.idUsuario), [usuario.idUsuario])
  const sucursales = useRecurso(() => organizacion.sucursales(), [])
  const alcance = useRecurso(() => usuarios.alcance(usuario.idUsuario), [usuario.idUsuario])

  const asignadas = alcance.datos ?? []
  const disponibles = (sucursales.datos ?? []).filter(
    (sucursal) => !asignadas.includes(sucursal.idSucursal),
  )

  return (
    <div className="modal-fondo" role="presentation" onClick={onCerrar}>
      <div className="modal" role="dialog" aria-modal="true" aria-label="Detalle del usuario" onClick={(e) => e.stopPropagation()}>
        <h3>{usuario.nombreUsuario}</h3>

        <h4>Rol</h4>
        <div className="acciones-fila">
          <select value={rol} onChange={(e) => setRol(e.target.value)}>
            {roles.map((disponible) => (
              <option key={disponible.idRol} value={disponible.codigo}>{disponible.nombre}</option>
            ))}
          </select>
          <button
            type="button"
            disabled={enviando || rol === usuario.codigoRol}
            onClick={() =>
              operar(
                () => usuarios.cambiarRol(usuario.idUsuario, rol),
                'Rol cambiado. Las sesiones de esa persona se cerraron.',
              )
            }
          >
            Cambiar rol
          </button>
        </div>
        <p className="ayuda">
          Cambiar el rol cierra las sesiones de esa persona: si no, seguiría operando con el rol
          anterior hasta que su token venza.
        </p>

        <h4>Sucursales donde puede operar</h4>
        <p className="ayuda">
          Sin ninguna asignada, no puede operar en ninguna. Los roles que no trabajan por sucursal
          —como Directivo— no la necesitan.
        </p>
        {alcance.cargando || sucursales.cargando ? (
          <Cargando />
        ) : (
          <>
            <div className="acciones-fila">
              {asignadas.length === 0 && <span className="ayuda">Sin sucursales asignadas.</span>}
              {asignadas.map((idSucursal) => {
                const sucursal = (sucursales.datos ?? []).find((s) => s.idSucursal === idSucursal)
                return (
                  <span key={idSucursal} className="etiqueta etiqueta-activo">
                    {sucursal?.nombre ?? idSucursal}
                    <button
                      type="button"
                      className="quiet-action"
                      disabled={enviando}
                      onClick={async () => {
                        await operar(
                          () => usuarios.quitarSucursal(usuario.idUsuario, idSucursal),
                          'Sucursal quitada del alcance.',
                        )
                        alcance.recargar()
                      }}
                    >
                      quitar
                    </button>
                  </span>
                )
              })}
            </div>

            {disponibles.length > 0 && (
              <div className="acciones-fila">
                <select
                  defaultValue=""
                  onChange={async (evento) => {
                    if (!evento.target.value) {
                      return
                    }

                    await operar(
                      () =>
                        usuarios.asignarSucursal({
                          idUsuario: usuario.idUsuario,
                          idSucursal: Number(evento.target.value),
                          esPredeterminada: asignadas.length === 0,
                        }),
                      'Sucursal agregada al alcance.',
                    )
                    alcance.recargar()
                  }}
                >
                  <option value="">Agregar sucursal</option>
                  {disponibles.map((sucursal) => (
                    <option key={sucursal.idSucursal} value={sucursal.idSucursal}>
                      {sucursal.codigo} · {sucursal.nombre}
                    </option>
                  ))}
                </select>
              </div>
            )}
          </>
        )}

        <h4>Historial de la cuenta</h4>
        {eventos.cargando ? (
          <Cargando />
        ) : (
          <Tabla
            columnas={[
              { clave: 'fecha', titulo: 'Fecha', render: (f) => formatearFecha(f.fecha) },
              { clave: 'tipo', titulo: 'Qué pasó', render: (f) => ETIQUETAS_EVENTO[f.tipo] ?? f.tipo },
              { clave: 'quien', titulo: 'Quién', render: (f) => f.nombreEjecutor ?? f.idUsuarioEjecutor },
              {
                clave: 'valores',
                titulo: 'Cambio',
                render: (f) =>
                  f.valorAnterior || f.valorNuevo ? `${f.valorAnterior ?? '—'} → ${f.valorNuevo ?? '—'}` : '—',
              },
            ]}
            filas={eventos.datos ?? []}
            clave={(f) => f.idEvento}
            vacio="Sin movimientos registrados."
          />
        )}

        <div className="actions">
          <button type="button" onClick={onCerrar}>Cerrar</button>
        </div>
      </div>
    </div>
  )
}
