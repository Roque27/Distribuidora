import { useCallback, useEffect, useState } from 'react'
import { login, logout, logoutAll, restoreSession } from './authClient.js'
import { cartera } from './carteraClient.js'
import TomaPedido from './TomaPedido.jsx'
import './App.css'

function App() {
  const [user, setUser] = useState(null)
  const [identifier, setIdentifier] = useState('')
  const [password, setPassword] = useState('')
  const [loading, setLoading] = useState(true)
  const [submitting, setSubmitting] = useState(false)
  const [error, setError] = useState('')
  const [clientes, setClientes] = useState(null)
  const [errorCartera, setErrorCartera] = useState('')

  // Comercio y sucursal que se está atendiendo. Nulo mientras el vendedor no
  // eligió ninguno: la cartera sola no dice a quién le está vendiendo ahora.
  const [visita, setVisita] = useState(null)

  const cargarCartera = useCallback(async (usuario) => {
    setClientes(null)
    setVisita(null)
    setErrorCartera('')

    if (!usuario) {
      return
    }

    try {
      setClientes(await cartera())
    } catch (fallo) {
      setErrorCartera(fallo.message)
    }
  }, [])

  useEffect(() => {
    let mounted = true

    restoreSession()
      .then(async (restoredUser) => {
        if (mounted) {
          setUser(restoredUser)
          await cargarCartera(restoredUser)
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
  }, [cargarCartera])

  async function handleSubmit(event) {
    event.preventDefault()
    setSubmitting(true)
    setError('')

    try {
      const autenticado = await login(identifier, password)
      setUser(autenticado)
      setPassword('')
      await cargarCartera(autenticado)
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
      setClientes(null)
    } catch (requestError) {
      setError(requestError.message)
    } finally {
      setSubmitting(false)
    }
  }

  return (
    <main className="application-shell">
      <header className="application-header">
        <span className="product-mark">D</span>
        <div>
          <p className="eyebrow">Distribuidora</p>
          <h1>Operación móvil</h1>
        </div>
      </header>

      {loading ? (
        <p className="status">Recuperando sesión.</p>
      ) : user ? (
        <section className="workspace" aria-labelledby="workspace-title">
          <div>
            <p className="eyebrow">Sesión activa</p>
            <h2 id="workspace-title">{user.nombreUsuario}</h2>
            <p className="role">{user.codigoRol}</p>
          </div>
          <p className="eyebrow">Tu cartera</p>

          {errorCartera && <p className="form-error" role="alert">{errorCartera}</p>}

          {clientes === null && !errorCartera && <p className="status">Cargando cartera.</p>}

          {clientes?.length === 0 && (
            <p className="status">
              Todavía no tenés comercios asignados. Los asigna administración desde Web Core.
            </p>
          )}

          {clientes?.length > 0 && (
            <ul className="user-details">
              {clientes.map((cliente) => (
                <li key={cliente.idCliente}>
                  <strong>{cliente.nombreComercial ?? cliente.razonSocial}</strong>
                  <div className="role">{cliente.codigo}</div>
                  <div className="role">
                    {/*
                      Sin sucursales no es "sin datos": es que el alcance del
                      vendedor y las sucursales habilitadas al comercio no se
                      cruzan en ninguna, y por eso no lo puede atender.
                    */}
                    {cliente.sucursales.length === 0
                      ? 'Sin sucursales en común: no podés operar para este comercio.'
                      : cliente.sucursales.map((sucursal) => sucursal.nombreSucursal).join(' · ')}
                  </div>
                  {cliente.sucursales.length > 0 && (
                    <div className="actions">
                      {cliente.sucursales.map((sucursal) => (
                        <button
                          key={sucursal.idSucursal}
                          type="button"
                          className={
                            visita?.cliente.idCliente === cliente.idCliente &&
                            visita?.idSucursal === sucursal.idSucursal
                              ? undefined
                              : 'quiet-action'
                          }
                          onClick={() =>
                            setVisita({ cliente, idSucursal: sucursal.idSucursal })
                          }
                        >
                          Atender en {sucursal.nombreSucursal}
                        </button>
                      ))}
                    </div>
                  )}
                </li>
              ))}
            </ul>
          )}

          {/*
            La clave incluye comercio y sucursal: cambiar de visita arranca un
            carrito nuevo en lugar de arrastrar el estado del anterior. El
            borrador del comercio anterior queda en el servidor y se retoma al
            volver.
          */}
          {visita && (
            <TomaPedido
              key={`${visita.cliente.idCliente}:${visita.idSucursal}`}
              cliente={visita.cliente}
              idSucursal={visita.idSucursal}
            />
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
      ) : (
        <section className="sign-in" aria-labelledby="sign-in-title">
          <div className="sign-in-copy">
            <p className="eyebrow">Acceso de campo</p>
            <h2 id="sign-in-title">Identificación de usuario</h2>
            <p>Ventas, entregas y seguimiento operativo.</p>
          </div>
          <form onSubmit={handleSubmit}>
            <label htmlFor="identifier">Usuario o correo</label>
            <input id="identifier" value={identifier} onChange={(event) => setIdentifier(event.target.value)} autoComplete="username" required />
            <label htmlFor="password">Contraseña</label>
            <input id="password" type="password" value={password} onChange={(event) => setPassword(event.target.value)} autoComplete="current-password" required />
            {error && <p className="form-error" role="alert">{error}</p>}
            <button type="submit" disabled={submitting}>{submitting ? 'Ingresando' : 'Ingresar'}</button>
          </form>
        </section>
      )}
    </main>
  )
}

export default App
