import { useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { clientes, formatearDomicilio, formatearFecha } from '../clientesClient.js'
import { organizacion } from '../inventarioClient.js'
import { usuarios } from '../usuariosClient.js'
import { Campo, Cargando, Casilla, Confirmacion, Mensaje, Tabla } from '../components/Ui.jsx'
import { useRecurso } from '../hooks/useRecurso.js'
import { useSesion } from '../sesion.js'

const SECCIONES = [
  { clave: 'contactos', titulo: 'Contactos' },
  { clave: 'domicilios', titulo: 'Domicilios' },
  { clave: 'sucursales', titulo: 'Sucursales' },
  { clave: 'comercial', titulo: 'Asignación comercial' },
]

const CONTACTO_VACIO = { nombre: '', funcion: '', telefono: '', email: '', esPredeterminado: false }

const DOMICILIO_VACIO = {
  calle: '',
  numero: '',
  piso: '',
  departamento: '',
  localidad: '',
  provincia: '',
  codigoPostal: '',
  referencia: '',
  esComercial: true,
  esFacturacion: false,
  esEntrega: false,
  esEntregaPredeterminado: false,
}

export default function Cliente() {
  const { idCliente } = useParams()
  const { puedeAdministrar } = useSesion()

  const [seccion, setSeccion] = useState('contactos')
  const [mensaje, setMensaje] = useState('')
  const [error, setError] = useState('')
  const [enviando, setEnviando] = useState(false)

  const cliente = useRecurso(() => clientes.obtener(idCliente), [idCliente])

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

  if (cliente.cargando) {
    return <Cargando />
  }

  if (!cliente.datos) {
    return (
      <section>
        <Mensaje error={cliente.error || 'El cliente no existe.'} />
        <Link to="/comercial/clientes">Volver al padrón</Link>
      </section>
    )
  }

  const comun = { idCliente, puedeAdministrar, enviando, operar }

  return (
    <section>
      <header className="pagina-encabezado">
        <div>
          <p className="eyebrow">
            <Link to="/comercial/clientes">Clientes</Link>
          </p>
          <h2>{cliente.datos.razonSocial}</h2>
          <div className="acciones-fila">
            <code>{cliente.datos.codigo}</code>
            {cliente.datos.numeroIdentificacion && (
              <span className="etiqueta">
                {cliente.datos.tipoIdentificacion} {cliente.datos.numeroIdentificacion}
              </span>
            )}
            <span className={cliente.datos.activo ? 'etiqueta etiqueta-activo' : 'etiqueta etiqueta-inactivo'}>
              {cliente.datos.activo ? 'activo' : 'inactivo'}
            </span>
          </div>
        </div>
      </header>

      <Mensaje error={error} exito={mensaje} />

      <nav className="acciones-fila" aria-label="Secciones del cliente">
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

      {seccion === 'contactos' && <Contactos {...comun} />}
      {seccion === 'domicilios' && <Domicilios {...comun} />}
      {seccion === 'sucursales' && <Sucursales {...comun} />}
      {seccion === 'comercial' && <Comercial {...comun} />}
    </section>
  )
}

function Contactos({ idCliente, puedeAdministrar, enviando, operar }) {
  const recurso = useRecurso(() => clientes.contactos(idCliente), [idCliente])
  const [editando, setEditando] = useState(null)
  const [formulario, setFormulario] = useState(CONTACTO_VACIO)

  async function guardar(evento) {
    evento.preventDefault()

    const guardado = await operar(
      () =>
        editando === 'nuevo'
          ? clientes.crearContacto(idCliente, formulario)
          : clientes.actualizarContacto(idCliente, editando, formulario),
      'Contacto guardado.',
      recurso.recargar,
    )

    if (guardado) {
      setEditando(null)
    }
  }

  return (
    <>
      <div className="pagina-encabezado">
        <p className="ayuda">
          Un contacto no es una cuenta de acceso: no hace falta que tenga portal. Puede haber un
          predeterminado por función, y "Compras" y "compras" son la misma función.
        </p>
        {puedeAdministrar && (
          <button
            type="button"
            disabled={enviando}
            onClick={() => {
              setEditando('nuevo')
              setFormulario(CONTACTO_VACIO)
            }}
          >
            Nuevo contacto
          </button>
        )}
      </div>

      {editando !== null && (
        <form className="formulario-panel" onSubmit={guardar}>
          <div className="formulario-grilla">
            <Campo etiqueta="Nombre" id="co-nombre">
              <input
                id="co-nombre"
                value={formulario.nombre}
                maxLength={150}
                onChange={(e) => setFormulario({ ...formulario, nombre: e.target.value })}
                required
              />
            </Campo>
            <Campo etiqueta="Función" id="co-funcion">
              <input
                id="co-funcion"
                value={formulario.funcion}
                maxLength={100}
                placeholder="Compras, Pagos"
                onChange={(e) => setFormulario({ ...formulario, funcion: e.target.value })}
              />
            </Campo>
            <Campo etiqueta="Teléfono" id="co-telefono">
              <input
                id="co-telefono"
                value={formulario.telefono}
                maxLength={50}
                onChange={(e) => setFormulario({ ...formulario, telefono: e.target.value })}
              />
            </Campo>
            <Campo etiqueta="Correo" id="co-email">
              <input
                id="co-email"
                type="email"
                value={formulario.email}
                maxLength={255}
                onChange={(e) => setFormulario({ ...formulario, email: e.target.value })}
              />
            </Campo>
          </div>
          <Casilla
            id="co-predeterminado"
            etiqueta="Predeterminado para su función"
            checked={formulario.esPredeterminado}
            onChange={(valor) => setFormulario({ ...formulario, esPredeterminado: valor })}
          />
          <div className="acciones-formulario">
            <button type="submit" disabled={enviando}>Guardar</button>
            <button type="button" className="quiet-action" onClick={() => setEditando(null)}>
              Cancelar
            </button>
          </div>
        </form>
      )}

      <Mensaje error={recurso.error} />

      {recurso.cargando ? (
        <Cargando />
      ) : (
        <Tabla
          columnas={[
            { clave: 'nombre', titulo: 'Nombre', render: (f) => f.nombre },
            { clave: 'funcion', titulo: 'Función', render: (f) => f.funcion ?? '—' },
            {
              clave: 'canales',
              titulo: 'Contacto',
              render: (f) => [f.telefono, f.email].filter(Boolean).join(' · ') || '—',
            },
            {
              clave: 'estado',
              titulo: 'Estado',
              render: (f) => (
                <div className="acciones-fila">
                  {f.esPredeterminado && <span className="etiqueta etiqueta-activo">predeterminado</span>}
                  {!f.activo && <span className="etiqueta etiqueta-inactivo">inactivo</span>}
                </div>
              ),
            },
            {
              clave: 'acciones',
              titulo: 'Acciones',
              render: (f) =>
                puedeAdministrar ? (
                  <div className="acciones-fila">
                    <button
                      type="button"
                      className="quiet-action"
                      disabled={enviando}
                      onClick={() => {
                        setEditando(f.idContacto)
                        setFormulario({
                          nombre: f.nombre,
                          funcion: f.funcion ?? '',
                          telefono: f.telefono ?? '',
                          email: f.email ?? '',
                          esPredeterminado: f.esPredeterminado,
                        })
                      }}
                    >
                      Editar
                    </button>
                    <button
                      type="button"
                      className="quiet-action"
                      disabled={enviando}
                      onClick={() =>
                        operar(
                          () =>
                            f.activo
                              ? clientes.inactivarContacto(f.idContacto)
                              : clientes.activarContacto(f.idContacto),
                          f.activo ? 'Contacto inactivado.' : 'Contacto reactivado.',
                          recurso.recargar,
                        )
                      }
                    >
                      {f.activo ? 'Inactivar' : 'Reactivar'}
                    </button>
                  </div>
                ) : null,
            },
          ]}
          filas={recurso.datos ?? []}
          clave={(f) => f.idContacto}
          vacio="El cliente todavía no tiene contactos."
        />
      )}
    </>
  )
}

function Domicilios({ idCliente, puedeAdministrar, enviando, operar }) {
  const recurso = useRecurso(() => clientes.domicilios(idCliente), [idCliente])
  const [editando, setEditando] = useState(null)
  const [formulario, setFormulario] = useState(DOMICILIO_VACIO)

  const sinEntregaPredeterminada =
    (recurso.datos ?? []).some((d) => d.activo && d.esEntrega) &&
    !(recurso.datos ?? []).some((d) => d.activo && d.esEntregaPredeterminado)

  async function guardar(evento) {
    evento.preventDefault()

    const guardado = await operar(
      () =>
        editando === 'nuevo'
          ? clientes.crearDomicilio(idCliente, formulario)
          : clientes.actualizarDomicilio(idCliente, editando, formulario),
      'Domicilio guardado.',
      recurso.recargar,
    )

    if (guardado) {
      setEditando(null)
    }
  }

  return (
    <>
      <div className="pagina-encabezado">
        <p className="ayuda">
          Un domicilio puede ser comercial, de facturación, de entrega o una combinación. Hay un
          solo predeterminado de entrega, y los pedidos van a copiarlo como instantánea.
        </p>
        {puedeAdministrar && (
          <button
            type="button"
            disabled={enviando}
            onClick={() => {
              setEditando('nuevo')
              setFormulario(DOMICILIO_VACIO)
            }}
          >
            Nuevo domicilio
          </button>
        )}
      </div>

      {sinEntregaPredeterminada && (
        <Mensaje error="Hay domicilios de entrega pero ninguno predeterminado: hay que elegir uno antes de crear un pedido que requiera entrega." />
      )}

      {editando !== null && (
        <form className="formulario-panel" onSubmit={guardar}>
          <div className="formulario-grilla">
            <Campo etiqueta="Calle" id="do-calle">
              <input
                id="do-calle"
                value={formulario.calle}
                maxLength={200}
                onChange={(e) => setFormulario({ ...formulario, calle: e.target.value })}
                required
              />
            </Campo>
            <Campo etiqueta="Número" id="do-numero">
              <input
                id="do-numero"
                value={formulario.numero}
                maxLength={20}
                onChange={(e) => setFormulario({ ...formulario, numero: e.target.value })}
              />
            </Campo>
            <Campo etiqueta="Piso" id="do-piso">
              <input
                id="do-piso"
                value={formulario.piso}
                maxLength={20}
                onChange={(e) => setFormulario({ ...formulario, piso: e.target.value })}
              />
            </Campo>
            <Campo etiqueta="Departamento" id="do-depto">
              <input
                id="do-depto"
                value={formulario.departamento}
                maxLength={20}
                onChange={(e) => setFormulario({ ...formulario, departamento: e.target.value })}
              />
            </Campo>
            <Campo etiqueta="Localidad" id="do-localidad">
              <input
                id="do-localidad"
                value={formulario.localidad}
                maxLength={150}
                onChange={(e) => setFormulario({ ...formulario, localidad: e.target.value })}
                required
              />
            </Campo>
            <Campo etiqueta="Provincia" id="do-provincia">
              <input
                id="do-provincia"
                value={formulario.provincia}
                maxLength={150}
                onChange={(e) => setFormulario({ ...formulario, provincia: e.target.value })}
              />
            </Campo>
            <Campo etiqueta="Código postal" id="do-cp">
              <input
                id="do-cp"
                value={formulario.codigoPostal}
                maxLength={20}
                onChange={(e) => setFormulario({ ...formulario, codigoPostal: e.target.value })}
              />
            </Campo>
            <Campo etiqueta="Referencia" id="do-referencia" ayuda="Cómo encontrarlo o dónde entregar.">
              <input
                id="do-referencia"
                value={formulario.referencia}
                maxLength={300}
                onChange={(e) => setFormulario({ ...formulario, referencia: e.target.value })}
              />
            </Campo>
          </div>
          <div className="capacidades">
            <Casilla
              id="do-comercial"
              etiqueta="Comercial"
              checked={formulario.esComercial}
              onChange={(valor) => setFormulario({ ...formulario, esComercial: valor })}
            />
            <Casilla
              id="do-facturacion"
              etiqueta="Facturación"
              checked={formulario.esFacturacion}
              onChange={(valor) => setFormulario({ ...formulario, esFacturacion: valor })}
            />
            <Casilla
              id="do-entrega"
              etiqueta="Entrega"
              checked={formulario.esEntrega}
              onChange={(valor) =>
                setFormulario({
                  ...formulario,
                  esEntrega: valor,
                  esEntregaPredeterminado: valor && formulario.esEntregaPredeterminado,
                })
              }
            />
            <Casilla
              id="do-predeterminado"
              etiqueta="Entrega predeterminada"
              disabled={!formulario.esEntrega}
              checked={formulario.esEntregaPredeterminado}
              onChange={(valor) => setFormulario({ ...formulario, esEntregaPredeterminado: valor })}
            />
          </div>
          <div className="acciones-formulario">
            <button type="submit" disabled={enviando}>Guardar</button>
            <button type="button" className="quiet-action" onClick={() => setEditando(null)}>
              Cancelar
            </button>
          </div>
        </form>
      )}

      <Mensaje error={recurso.error} />

      {recurso.cargando ? (
        <Cargando />
      ) : (
        <Tabla
          columnas={[
            { clave: 'domicilio', titulo: 'Domicilio', render: (f) => formatearDomicilio(f) },
            { clave: 'referencia', titulo: 'Referencia', render: (f) => f.referencia ?? '—' },
            {
              clave: 'clasificacion',
              titulo: 'Uso',
              render: (f) => (
                <div className="capacidades">
                  {f.esComercial && <span className="etiqueta">comercial</span>}
                  {f.esFacturacion && <span className="etiqueta">facturación</span>}
                  {f.esEntrega && <span className="etiqueta">entrega</span>}
                  {f.esEntregaPredeterminado && (
                    <span className="etiqueta etiqueta-activo">predeterminado</span>
                  )}
                  {!f.activo && <span className="etiqueta etiqueta-inactivo">inactivo</span>}
                </div>
              ),
            },
            {
              clave: 'acciones',
              titulo: 'Acciones',
              render: (f) =>
                puedeAdministrar ? (
                  <div className="acciones-fila">
                    <button
                      type="button"
                      className="quiet-action"
                      disabled={enviando}
                      onClick={() => {
                        setEditando(f.idDomicilio)
                        setFormulario({
                          calle: f.calle,
                          numero: f.numero ?? '',
                          piso: f.piso ?? '',
                          departamento: f.departamento ?? '',
                          localidad: f.localidad,
                          provincia: f.provincia ?? '',
                          codigoPostal: f.codigoPostal ?? '',
                          referencia: f.referencia ?? '',
                          esComercial: f.esComercial,
                          esFacturacion: f.esFacturacion,
                          esEntrega: f.esEntrega,
                          esEntregaPredeterminado: f.esEntregaPredeterminado,
                        })
                      }}
                    >
                      Editar
                    </button>
                    <button
                      type="button"
                      className="quiet-action"
                      disabled={enviando}
                      onClick={() =>
                        operar(
                          () =>
                            f.activo
                              ? clientes.inactivarDomicilio(f.idDomicilio)
                              : clientes.activarDomicilio(f.idDomicilio),
                          f.activo ? 'Domicilio inactivado.' : 'Domicilio reactivado.',
                          recurso.recargar,
                        )
                      }
                    >
                      {f.activo ? 'Inactivar' : 'Reactivar'}
                    </button>
                  </div>
                ) : null,
            },
          ]}
          filas={recurso.datos ?? []}
          clave={(f) => f.idDomicilio}
          vacio="El cliente todavía no tiene domicilios."
        />
      )}
    </>
  )
}

function Sucursales({ idCliente, puedeAdministrar, enviando, operar }) {
  const recurso = useRecurso(() => clientes.sucursales(idCliente), [idCliente])
  const disponibles = useRecurso(() => organizacion.sucursales(), [])
  const [revocar, setRevocar] = useState(null)

  const habilitadas = recurso.datos ?? []
  const sinHabilitar = (disponibles.datos ?? []).filter(
    (sucursal) => !habilitadas.some((h) => h.idSucursal === sucursal.idSucursal && h.activo),
  )

  return (
    <>
      <p className="ayuda">
        El cliente compra en las sucursales habilitadas y un pedido nunca mezcla dos. Revocar una no
        altera los pedidos anteriores. La principal no se puede revocar: primero hay que nombrar otra.
      </p>

      <Mensaje error={recurso.error || disponibles.error} />

      {puedeAdministrar && sinHabilitar.length > 0 && (
        <form className="formulario-fila" onSubmit={(e) => e.preventDefault()}>
          <Campo etiqueta="Habilitar sucursal" id="su-agregar">
            <select
              id="su-agregar"
              value=""
              onChange={(evento) => {
                if (!evento.target.value) {
                  return
                }

                operar(
                  () =>
                    clientes.habilitarSucursal(idCliente, {
                      idSucursal: Number(evento.target.value),
                      esPrincipal: false,
                    }),
                  'Sucursal habilitada.',
                  recurso.recargar,
                )
              }}
            >
              <option value="">Elegir</option>
              {sinHabilitar.map((sucursal) => (
                <option key={sucursal.idSucursal} value={sucursal.idSucursal}>
                  {sucursal.codigo} · {sucursal.nombre}
                </option>
              ))}
            </select>
          </Campo>
        </form>
      )}

      {recurso.cargando ? (
        <Cargando />
      ) : (
        <Tabla
          columnas={[
            { clave: 'codigo', titulo: 'Código', render: (f) => <code>{f.codigoSucursal}</code> },
            { clave: 'nombre', titulo: 'Sucursal', render: (f) => f.nombreSucursal },
            { clave: 'desde', titulo: 'Habilitada desde', render: (f) => formatearFecha(f.fechaAlta) },
            {
              clave: 'estado',
              titulo: 'Estado',
              render: (f) => (
                <div className="acciones-fila">
                  {f.esPrincipal && <span className="etiqueta etiqueta-activo">principal</span>}
                  <span className={f.activo ? 'etiqueta' : 'etiqueta etiqueta-inactivo'}>
                    {f.activo ? 'habilitada' : 'revocada'}
                  </span>
                </div>
              ),
            },
            {
              clave: 'acciones',
              titulo: 'Acciones',
              render: (f) =>
                puedeAdministrar && f.activo ? (
                  <div className="acciones-fila">
                    {!f.esPrincipal && (
                      <>
                        <button
                          type="button"
                          className="quiet-action"
                          disabled={enviando}
                          onClick={() =>
                            operar(
                              () =>
                                clientes.habilitarSucursal(idCliente, {
                                  idSucursal: f.idSucursal,
                                  esPrincipal: true,
                                }),
                              'Sucursal principal cambiada.',
                              recurso.recargar,
                            )
                          }
                        >
                          Hacer principal
                        </button>
                        <button
                          type="button"
                          className="quiet-action"
                          disabled={enviando}
                          onClick={() => setRevocar(f)}
                        >
                          Revocar
                        </button>
                      </>
                    )}
                  </div>
                ) : null,
            },
          ]}
          filas={habilitadas}
          clave={(f) => f.idSucursal}
          vacio="Sin sucursales habilitadas."
        />
      )}

      <Confirmacion
        abierto={revocar !== null}
        titulo="Revocar la habilitación"
        detalle={`${revocar?.nombreSucursal} deja de admitir pedidos nuevos de este cliente. Los pedidos anteriores no se tocan.`}
        onConfirmar={async () => {
          const objetivo = revocar
          setRevocar(null)
          await operar(
            () => clientes.revocarSucursal(idCliente, objetivo.idSucursal),
            'Habilitación revocada.',
            recurso.recargar,
          )
        }}
        onCancelar={() => setRevocar(null)}
      />
    </>
  )
}

function Comercial({ idCliente, puedeAdministrar, enviando, operar }) {
  return (
    <>
      <p className="ayuda">
        El vendedor es personal de calle de la distribuidora y el preventista un representante
        externo: representan relaciones distintas y pueden coexistir. Hay uno activo de cada tipo, y
        reasignar cierra el anterior sin borrarlo.
      </p>

      <Asignacion
        idCliente={idCliente}
        tipo="Vendedor"
        titulo="Vendedor"
        rol="VENDEDOR"
        puedeAdministrar={puedeAdministrar}
        enviando={enviando}
        operar={operar}
      />
      <Asignacion
        idCliente={idCliente}
        tipo="Preventista"
        titulo="Preventista"
        rol="PREVENTISTA"
        puedeAdministrar={puedeAdministrar}
        enviando={enviando}
        operar={operar}
      />
    </>
  )
}

function Asignacion({ idCliente, tipo, titulo, rol, puedeAdministrar, enviando, operar }) {
  const recurso = useRecurso(() => clientes.asignaciones(idCliente, tipo), [idCliente, tipo])
  const candidatos = useRecurso(
    () => usuarios.buscar({ codigoRol: rol, activo: true, tamano: 100 }),
    [rol],
  )
  const [idUsuario, setIdUsuario] = useState('')

  const ahora = new Date()
  const vigente = (recurso.datos ?? []).find(
    (a) => new Date(a.vigencia.desde) <= ahora && (!a.vigencia.hasta || new Date(a.vigencia.hasta) > ahora),
  )

  return (
    <>
      <h3>{titulo}</h3>

      <div className="acciones-fila">
        {vigente ? (
          <>
            <strong>{vigente.nombreUsuario}</strong>
            {!vigente.usuarioActivo && (
              <span className="etiqueta etiqueta-inactivo">inactivo, reasignar</span>
            )}
          </>
        ) : (
          <span className="ayuda">Sin asignar.</span>
        )}
      </div>

      {puedeAdministrar && (
        <form className="formulario-fila" onSubmit={(e) => e.preventDefault()}>
          <Campo etiqueta={`Asignar ${titulo.toLowerCase()}`} id={`as-${tipo}`}>
            <select
              id={`as-${tipo}`}
              value={idUsuario}
              onChange={(e) => setIdUsuario(e.target.value)}
            >
              <option value="">Elegir</option>
              {(candidatos.datos?.elementos ?? []).map((usuario) => (
                <option key={usuario.idUsuario} value={usuario.idUsuario}>
                  {usuario.nombreUsuario}
                </option>
              ))}
            </select>
          </Campo>
          <button
            type="button"
            disabled={enviando || !idUsuario}
            onClick={async () => {
              const asignado = await operar(
                () =>
                  clientes.asignar(idCliente, tipo, {
                    idUsuario: Number(idUsuario),
                    desde: new Date().toISOString(),
                    hasta: null,
                  }),
                `${titulo} asignado. La asignación anterior queda cerrada.`,
                recurso.recargar,
              )

              if (asignado) {
                setIdUsuario('')
              }
            }}
          >
            Asignar
          </button>
        </form>
      )}

      <Mensaje error={recurso.error || candidatos.error} />

      {recurso.cargando ? (
        <Cargando />
      ) : (
        <Tabla
          columnas={[
            { clave: 'usuario', titulo: 'Usuario', render: (f) => f.nombreUsuario },
            { clave: 'desde', titulo: 'Desde', render: (f) => formatearFecha(f.vigencia.desde) },
            { clave: 'hasta', titulo: 'Hasta', render: (f) => formatearFecha(f.vigencia.hasta) },
          ]}
          filas={recurso.datos ?? []}
          clave={(f) => f.idAsignacion}
          vacio={`Sin ${titulo.toLowerCase()} asignado.`}
        />
      )}
    </>
  )
}
