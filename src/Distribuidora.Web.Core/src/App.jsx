import { useEffect, useState } from 'react'
import { login, logout, logoutAll, restoreSession } from './authClient.js'
import './App.css'

function App() {
  const [user, setUser] = useState(null)
  const [identifier, setIdentifier] = useState('')
  const [password, setPassword] = useState('')
  const [loading, setLoading] = useState(true)
  const [submitting, setSubmitting] = useState(false)
  const [error, setError] = useState('')

  useEffect(() => {
    let mounted = true

    restoreSession()
      .then((restoredUser) => {
        if (mounted) {
          setUser(restoredUser)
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
  }, [])

  async function handleSubmit(event) {
    event.preventDefault()
    setSubmitting(true)
    setError('')

    try {
      setUser(await login(identifier, password))
      setPassword('')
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
          <h1>Centro de operaciones</h1>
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
          <dl className="user-details">
            <div>
              <dt>Usuario</dt>
              <dd>{user.nombreUsuario}</dd>
            </div>
            <div>
              <dt>Correo</dt>
              <dd>{user.email}</dd>
            </div>
          </dl>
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
            <p className="eyebrow">Acceso interno</p>
            <h2 id="sign-in-title">Identificación de operador</h2>
            <p>Administración, supervisión y operación diaria.</p>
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
