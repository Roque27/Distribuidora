import { useState } from 'react'
import {
  accesos,
  claseEstado,
  ETIQUETAS_SOLICITUD,
  ETIQUETAS_VINCULO,
  formatearFecha,
} from '../accesosClient.js'
import { clientes } from '../clientesClient.js'
import { Campo, Cargando, Confirmacion, Mensaje, Tabla } from '../components/Ui.jsx'
import { useRecurso } from '../hooks/useRecurso.js'
import { useSesion } from '../sesion.js'

const SECCIONES = [
  { clave: 'solicitudes', titulo: 'Solicitudes' },
  { clave: 'vinculos', titulo: 'Cuentas vinculadas' },
]

export default function SolicitudesAcceso() {
  const { puedeAdministrar } = useSesion()
  const [seccion, setSeccion] = useState('solicitudes')
  const [mensaje, setMensaje] = useState('')
  const [error, setError] = useState('')
  const [enviando, setEnviando] = useState(false)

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

  return (
    <section>
      <header className="pagina-encabezado">
        <div>
          <p className="eyebrow">Comercial</p>
          <h2>Acceso al portal</h2>
          <p className="ayuda">
            Quien se autorregistra en Web B2B declara el comercio que dice representar, en texto. El
            sistema no lo busca por su cuenta: acá se busca en el padrón y se vincula. Hasta que
            alguien apruebe, la cuenta existe pero no puede entrar.
          </p>
        </div>
      </header>

      <Mensaje error={error} exito={mensaje} />

      <nav className="acciones-fila" aria-label="Secciones de acceso">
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

      {seccion === 'solicitudes' ? (
        <Solicitudes puedeAdministrar={puedeAdministrar} enviando={enviando} operar={operar} />
      ) : (
        <Vinculos puedeAdministrar={puedeAdministrar} enviando={enviando} operar={operar} />
      )}
    </section>
  )
}

function Solicitudes({ puedeAdministrar, enviando, operar }) {
  const [estado, setEstado] = useState('Pendiente')
  const recurso = useRecurso(() => accesos.solicitudes(estado), [estado])
  const [revisando, setRevisando] = useState(null)
  const [rechazo, setRechazo] = useState(null)

  return (
    <>
      <form className="formulario-fila" onSubmit={(e) => e.preventDefault()}>
        <Campo etiqueta="Estado" id="so-estado">
          <select id="so-estado" value={estado} onChange={(e) => setEstado(e.target.value)}>
            <option value="Pendiente">Pendientes</option>
            <option value="Aprobada">Aprobadas</option>
            <option value="Rechazada">Rechazadas</option>
            <option value="">Todas</option>
          </select>
        </Campo>
      </form>

      <Mensaje error={recurso.error} />

      {recurso.cargando ? (
        <Cargando />
      ) : (
        <Tabla
          columnas={[
            { clave: 'fecha', titulo: 'Solicitada', render: (f) => formatearFecha(f.fechaSolicitud) },
            {
              clave: 'cuenta',
              titulo: 'Cuenta',
              render: (f) => (
                <>
                  <code>{f.nombreUsuario}</code>
                  <div className="ayuda">{f.email}</div>
                </>
              ),
            },
            {
              clave: 'declarado',
              titulo: 'Comercio declarado',
              render: (f) => (
                <>
                  {f.comercioDeclarado}
                  {f.identificacionDeclarada && (
                    <div className="ayuda">{f.identificacionDeclarada}</div>
                  )}
                  {f.contactoDeclarado && <div className="ayuda">{f.contactoDeclarado}</div>}
                </>
              ),
            },
            {
              clave: 'estado',
              titulo: 'Estado',
              render: (f) => (
                <>
                  <span className={claseEstado(f.estado)}>{ETIQUETAS_SOLICITUD[f.estado]}</span>
                  {f.nombreRevisor && (
                    <div className="ayuda">
                      {f.nombreRevisor} · {formatearFecha(f.fechaEstado)}
                    </div>
                  )}
                  {f.motivo && <div className="ayuda">{f.motivo}</div>}
                </>
              ),
            },
            {
              clave: 'acciones',
              titulo: 'Acciones',
              render: (f) =>
                puedeAdministrar && f.estado === 'Pendiente' ? (
                  <div className="acciones-fila">
                    <button
                      type="button"
                      className="quiet-action"
                      disabled={enviando}
                      onClick={() => setRevisando(f)}
                    >
                      Vincular
                    </button>
                    <button
                      type="button"
                      className="quiet-action"
                      disabled={enviando}
                      onClick={() => setRechazo(f)}
                    >
                      Rechazar
                    </button>
                  </div>
                ) : null,
            },
          ]}
          filas={recurso.datos ?? []}
          clave={(f) => f.idSolicitud}
          vacio="No hay solicitudes para ese estado."
        />
      )}

      {revisando && (
        <Vinculacion
          solicitud={revisando}
          enviando={enviando}
          operar={operar}
          onCerrar={() => setRevisando(null)}
          onVinculada={() => {
            setRevisando(null)
            recurso.recargar()
          }}
        />
      )}

      <Confirmacion
        abierto={rechazo !== null}
        titulo="Rechazar la solicitud"
        detalle={`${rechazo?.nombreUsuario} no va a poder entrar. La cuenta no se borra y el rechazo queda registrado.`}
        onConfirmar={async () => {
          const objetivo = rechazo
          setRechazo(null)
          await operar(
            () => accesos.rechazar(objetivo.idSolicitud, 'Rechazada desde la bandeja'),
            'Solicitud rechazada.',
            recurso.recargar,
          )
        }}
        onCancelar={() => setRechazo(null)}
      />
    </>
  )
}

/**
 * Buscar el comercio en el padrón y vincular. Lo declarado se muestra al lado
 * del buscador porque es lo único que hay para decidir: el sistema no resolvió
 * nada por su cuenta.
 */
function Vinculacion({ solicitud, enviando, operar, onCerrar, onVinculada }) {
  const [texto, setTexto] = useState(solicitud.comercioDeclarado)
  const [idCliente, setIdCliente] = useState('')

  const encontrados = useRecurso(
    () => clientes.buscar({ texto, activo: true, tamano: 25 }),
    [texto],
  )

  return (
    <div className="modal-fondo" role="presentation" onClick={onCerrar}>
      <div
        className="modal"
        role="dialog"
        aria-modal="true"
        aria-label="Vincular la cuenta con un comercio"
        onClick={(e) => e.stopPropagation()}
      >
        <h3>Vincular {solicitud.nombreUsuario}</h3>

        <p className="ayuda">
          Declaró: <strong>{solicitud.comercioDeclarado}</strong>
          {solicitud.identificacionDeclarada && <> · {solicitud.identificacionDeclarada}</>}
          {solicitud.contactoDeclarado && <> · {solicitud.contactoDeclarado}</>}
        </p>

        <Campo etiqueta="Buscar comercio en el padrón" id="vi-texto">
          <input
            id="vi-texto"
            value={texto}
            onChange={(e) => {
              setTexto(e.target.value)
              setIdCliente('')
            }}
            placeholder="Razón social, código o identificación"
          />
        </Campo>

        <Campo etiqueta="Comercio" id="vi-cliente">
          <select id="vi-cliente" value={idCliente} onChange={(e) => setIdCliente(e.target.value)}>
            <option value="">Elegir</option>
            {(encontrados.datos?.elementos ?? []).map((fila) => (
              <option key={fila.cliente.idCliente} value={fila.cliente.idCliente}>
                {fila.cliente.codigo} · {fila.cliente.razonSocial}
                {fila.cliente.numeroIdentificacion ? ` · ${fila.cliente.numeroIdentificacion}` : ''}
              </option>
            ))}
          </select>
        </Campo>

        <Mensaje error={encontrados.error} />

        {!encontrados.cargando && (encontrados.datos?.elementos ?? []).length === 0 && (
          <p className="ayuda">
            No hay comercios que coincidan. Si todavía no está en el padrón, hay que darlo de alta
            antes de vincular la cuenta.
          </p>
        )}

        <div className="actions">
          <button
            type="button"
            disabled={enviando || !idCliente}
            onClick={async () => {
              const vinculada = await operar(
                () => accesos.aprobar(solicitud.idSolicitud, Number(idCliente), null),
                'Solicitud aprobada. La cuenta quedó activa y vinculada.',
              )

              if (vinculada) {
                onVinculada()
              }
            }}
          >
            Aprobar y vincular
          </button>
          <button type="button" className="quiet-action" onClick={onCerrar}>Cancelar</button>
        </div>
      </div>
    </div>
  )
}

function Vinculos({ puedeAdministrar, enviando, operar }) {
  const recurso = useRecurso(() => accesos.vinculos(), [])
  const [cambio, setCambio] = useState(null)

  return (
    <>
      <p className="ayuda">
        Un comercio puede tener varias cuentas aprobadas y todas ven lo mismo. Una cuenta se vincula
        con un solo comercio a la vez. Suspender o revocar corta el acceso y cierra sus sesiones.
      </p>

      <Mensaje error={recurso.error} />

      {recurso.cargando ? (
        <Cargando />
      ) : (
        <Tabla
          columnas={[
            {
              clave: 'cuenta',
              titulo: 'Cuenta',
              render: (f) => (
                <>
                  <code>{f.nombreUsuario}</code>
                  <div className="ayuda">{f.email}</div>
                </>
              ),
            },
            { clave: 'comercio', titulo: 'Comercio', render: (f) => f.razonSocial },
            {
              clave: 'estado',
              titulo: 'Estado',
              render: (f) => (
                <>
                  <span className={claseEstado(f.estado)}>{ETIQUETAS_VINCULO[f.estado]}</span>
                  <div className="ayuda">{formatearFecha(f.fechaEstado)}</div>
                  {f.motivo && <div className="ayuda">{f.motivo}</div>}
                </>
              ),
            },
            {
              clave: 'acciones',
              titulo: 'Acciones',
              render: (f) =>
                puedeAdministrar ? (
                  <div className="acciones-fila">
                    {f.estado !== 'Aprobada' && (
                      <button
                        type="button"
                        className="quiet-action"
                        disabled={enviando}
                        onClick={() => setCambio({ vinculo: f, estado: 'Aprobada' })}
                      >
                        Reactivar
                      </button>
                    )}
                    {f.estado === 'Aprobada' && (
                      <button
                        type="button"
                        className="quiet-action"
                        disabled={enviando}
                        onClick={() => setCambio({ vinculo: f, estado: 'Suspendida' })}
                      >
                        Suspender
                      </button>
                    )}
                    {f.estado !== 'Revocada' && (
                      <button
                        type="button"
                        className="quiet-action"
                        disabled={enviando}
                        onClick={() => setCambio({ vinculo: f, estado: 'Revocada' })}
                      >
                        Revocar
                      </button>
                    )}
                  </div>
                ) : null,
            },
          ]}
          filas={recurso.datos ?? []}
          clave={(f) => f.idClienteUsuario}
          vacio="Todavía no hay cuentas vinculadas."
        />
      )}

      <Confirmacion
        abierto={cambio !== null}
        titulo={
          cambio?.estado === 'Aprobada'
            ? 'Reactivar el acceso'
            : cambio?.estado === 'Suspendida'
              ? 'Suspender el acceso'
              : 'Revocar el acceso'
        }
        detalle={
          cambio?.estado === 'Aprobada'
            ? `${cambio?.vinculo.nombreUsuario} vuelve a operar para ${cambio?.vinculo.razonSocial}.`
            : `${cambio?.vinculo.nombreUsuario} deja de acceder a los datos de ${cambio?.vinculo.razonSocial} y sus sesiones se cierran. La cuenta no se borra.`
        }
        onConfirmar={async () => {
          const objetivo = cambio
          setCambio(null)
          await operar(
            () =>
              accesos.cambiarEstado(objetivo.vinculo.idClienteUsuario, objetivo.estado, null),
            'Estado del vínculo actualizado.',
            recurso.recargar,
          )
        }}
        onCancelar={() => setCambio(null)}
      />
    </>
  )
}
