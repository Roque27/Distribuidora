import { useCallback, useEffect, useState } from 'react'
import { login, logout, logoutAll, restoreSession } from './authClient.js'
import { cartera, contexto, registrar } from './portalClient.js'
import Comercio from './Comercio.jsx'
import './App.css'

const REGISTRO_VACIO = {
  nombreUsuario: '',
  email: '',
  password: '',
  comercioDeclarado: '',
  identificacionDeclarada: '',
  contactoDeclarado: '',
}

function App() {
  const [user, setUser] = useState(null)
  const [identifier, setIdentifier] = useState('')
  const [password, setPassword] = useState('')
  const [loading, setLoading] = useState(true)
  const [submitting, setSubmitting] = useState(false)
  const [error, setError] = useState('')
  const [registrando, setRegistrando] = useState(false)
  const [registro, setRegistro] = useState(REGISTRO_VACIO)
  const [aviso, setAviso] = useState('')

  // Contexto comercial: para qué comercio opera esta cuenta, o qué cartera
  // representa si es un preventista.
  const [comercio, setComercio] = useState(null)
  const [idSucursal, setIdSucursal] = useState('')
  const [carteraClientes, setCarteraClientes] = useState(null)
  const [errorContexto, setErrorContexto] = useState('')

  const cargarContexto = useCallback(async (usuario) => {
    setComercio(null)
    setCarteraClientes(null)
    setErrorContexto('')

    if (!usuario) {
      return
    }

    try {
      if (usuario.codigoRol === 'PREVENTISTA') {
        setCarteraClientes(await cartera())
        return
      }

      const resuelto = await contexto()
      setComercio(resuelto)
      setIdSucursal(String(resuelto.sucursales[0]?.idSucursal ?? ''))
    } catch (fallo) {
      setErrorContexto(fallo.message)
    }
  }, [])

  useEffect(() => {
    let mounted = true

    restoreSession()
      .then(async (restoredUser) => {
        if (mounted) {
          setUser(restoredUser)
          await cargarContexto(restoredUser)
        }
      })
      .catch(() => {
        if (mounted) {
          setError('No se pudo recuperar la sesión.')
        }
      })
      .finally(() => {
        if (mounted) {
          setLoading(false)
        }
      })

    return () => {
      mounted = false
    }
  }, [cargarContexto])

  async function handleSubmit(event) {
    event.preventDefault()
    setSubmitting(true)
    setError('')

    try {
      const autenticado = await login(identifier, password)
      setUser(autenticado)
      setPassword('')
      await cargarContexto(autenticado)
    } catch (requestError) {
      setError(requestError.message)
    } finally {
      setSubmitting(false)
    }
  }

  async function enviarRegistro(event) {
    event.preventDefault()
    setSubmitting(true)
    setError('')

    try {
      await registrar(registro)
      setRegistro(REGISTRO_VACIO)
      setRegistrando(false)
      setAviso(
        'Solicitud enviada. Un responsable la va a revisar; hasta entonces la cuenta no puede operar.',
      )
    } catch (requestError) {
      setError(requestError.message)
    } finally {
      setSubmitting(false)
    }
  }

  async function endSession(endAllSessions) {
    setSubmitting(true)
    setError('')

    try {
      if (endAllSessions) {
        await logoutAll()
      } else {
        await logout()
      }

      setUser(null)
      setComercio(null)
      setCarteraClientes(null)
    } catch (requestError) {
      setError(requestError.message)
    } finally {
      setSubmitting(false)
    }
  }

  if (loading) {
    return (
      <main className="application-shell">
        <p className="status">Recuperando sesión.</p>
      </main>
    )
  }

  return (
    <main className="application-shell">
      <header className="application-header">
        <span className="product-mark">D</span>
        <div>
          <p className="eyebrow">Distribuidora</p>
          <h1>Portal comercial</h1>
        </div>
      </header>

      {!user && (registrando ? (
        <section className="sign-in" aria-labelledby="registro-title">
          <div className="sign-in-copy">
            <p className="eyebrow">Solicitud de acceso</p>
            <h2 id="registro-title">Pedir acceso para un comercio</h2>
            <p>
              Contanos qué comercio representás. Un responsable revisa la solicitud y vincula la
              cuenta; hasta entonces no vas a poder operar.
            </p>
          </div>
          <form onSubmit={enviarRegistro}>
            <label htmlFor="reg-usuario">Usuario</label>
            <input
              id="reg-usuario"
              value={registro.nombreUsuario}
              onChange={(e) => setRegistro({ ...registro, nombreUsuario: e.target.value })}
              autoComplete="username"
              required
            />
            <label htmlFor="reg-email">Correo</label>
            <input
              id="reg-email"
              type="email"
              value={registro.email}
              onChange={(e) => setRegistro({ ...registro, email: e.target.value })}
              autoComplete="email"
              required
            />
            <label htmlFor="reg-password">Contraseña</label>
            <input
              id="reg-password"
              type="password"
              value={registro.password}
              onChange={(e) => setRegistro({ ...registro, password: e.target.value })}
              autoComplete="new-password"
              required
            />
            <label htmlFor="reg-comercio">Comercio que representás</label>
            <input
              id="reg-comercio"
              value={registro.comercioDeclarado}
              onChange={(e) => setRegistro({ ...registro, comercioDeclarado: e.target.value })}
              required
            />
            <label htmlFor="reg-identificacion">Identificación fiscal del comercio</label>
            <input
              id="reg-identificacion"
              value={registro.identificacionDeclarada}
              onChange={(e) => setRegistro({ ...registro, identificacionDeclarada: e.target.value })}
            />
            <label htmlFor="reg-contacto">Cómo contactarte</label>
            <input
              id="reg-contacto"
              value={registro.contactoDeclarado}
              onChange={(e) => setRegistro({ ...registro, contactoDeclarado: e.target.value })}
            />
            {error && <p className="form-error" role="alert">{error}</p>}
            <button type="submit" disabled={submitting}>
              {submitting ? 'Enviando' : 'Enviar solicitud'}
            </button>
            <button
              type="button"
              className="quiet-action"
              onClick={() => {
                setRegistrando(false)
                setError('')
              }}
            >
              Volver al ingreso
            </button>
          </form>
        </section>
      ) : (
        <section className="sign-in" aria-labelledby="sign-in-title">
          <div className="sign-in-copy">
            <p className="eyebrow">Acceso comercial</p>
            <h2 id="sign-in-title">Ingresar a la cuenta</h2>
            <p>Pedidos, precios y movimientos comerciales.</p>
          </div>
          <form onSubmit={handleSubmit}>
            <label htmlFor="identifier">Usuario o correo</label>
            <input id="identifier" value={identifier} onChange={(event) => setIdentifier(event.target.value)} autoComplete="username" required />
            <label htmlFor="password">Contraseña</label>
            <input id="password" type="password" value={password} onChange={(event) => setPassword(event.target.value)} autoComplete="current-password" required />
            {aviso && <p className="form-success" role="status">{aviso}</p>}
            {error && <p className="form-error" role="alert">{error}</p>}
            <button type="submit" disabled={submitting}>{submitting ? 'Ingresando' : 'Ingresar'}</button>
            <button
              type="button"
              className="quiet-action"
              onClick={() => {
                setRegistrando(true)
                setError('')
                setAviso('')
              }}
            >
              No tengo cuenta
            </button>
          </form>
        </section>
      ))}

      {user && (
        <section className="workspace" aria-labelledby="workspace-title">
          <div>
            <p className="eyebrow">Cuenta activa</p>
            <h2 id="workspace-title">{user.nombreUsuario}</h2>
            <p className="role">{user.codigoRol}</p>
          </div>

          {errorContexto && (
            <p className="form-error" role="alert">
              {errorContexto} Si acabás de pedir acceso, la solicitud todavía está en revisión.
            </p>
          )}

          {comercio && (
            <>
              <dl className="user-details">
                <div>
                  <dt>Comercio</dt>
                  <dd>{comercio.razonSocial}</dd>
                </div>
                <div>
                  <dt>Código</dt>
                  <dd>{comercio.codigoCliente}</dd>
                </div>
              </dl>

              {!comercio.clienteActivo && (
                <p className="form-error" role="alert">
                  El comercio está inactivo: no podés originar pedidos nuevos.
                </p>
              )}

              {comercio.sucursales.length === 0 ? (
                <p className="form-error" role="alert">
                  El comercio no tiene sucursales habilitadas. Sin una sucursal no se puede consultar
                  el catálogo ni crear pedidos.
                </p>
              ) : (
                <>
                  <label htmlFor="sucursal">Sucursal donde comprás</label>
                  <select
                    id="sucursal"
                    value={idSucursal}
                    onChange={(event) => setIdSucursal(event.target.value)}
                  >
                    {comercio.sucursales.map((sucursal) => (
                      <option key={sucursal.idSucursal} value={sucursal.idSucursal}>
                        {sucursal.nombreSucursal}
                        {sucursal.esPrincipal ? ' (principal)' : ''}
                      </option>
                    ))}
                  </select>
                  {idSucursal && (
                    <Comercio
                      key={idSucursal}
                      idSucursal={idSucursal}
                      puedeComprar={comercio.clienteActivo}
                      idUsuario={user.idUsuario}
                    />
                  )}
                </>
              )}
            </>
          )}

          {carteraClientes && (
            <>
              <p className="eyebrow">Tu cartera</p>
              {carteraClientes.length === 0 ? (
                <p className="status">Todavía no tenés comercios asignados.</p>
              ) : (
                <ul className="user-details">
                  {carteraClientes.map((cliente) => (
                    <li key={cliente.idCliente}>
                      <strong>{cliente.razonSocial}</strong>
                      <div className="role">
                        {cliente.sucursales.length === 0
                          ? 'Sin sucursales en común: no podés operar para este comercio.'
                          : cliente.sucursales.map((s) => s.nombreSucursal).join(' · ')}
                      </div>
                    </li>
                  ))}
                </ul>
              )}
            </>
          )}

          <div className="actions">
            <button type="button" onClick={() => endSession(false)} disabled={submitting}>
              Cerrar sesión
            </button>
            <button type="button" className="quiet-action" onClick={() => endSession(true)} disabled={submitting}>
              Cerrar todas
            </button>
          </div>
        </section>
      )}
    </main>
  )
}

export default App
