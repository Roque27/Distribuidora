import { useEffect, useMemo, useState } from 'react'
import { Navigate, Route, Routes } from 'react-router-dom'
import { credencialPendiente, login, logout, logoutAll, restoreSession } from './authClient.js'
import Layout from './layout/Layout.jsx'
import Panel from './paginas/Panel.jsx'
import Categorias from './paginas/Categorias.jsx'
import Marcas from './paginas/Marcas.jsx'
import Productos from './paginas/Productos.jsx'
import Producto from './paginas/Producto.jsx'
import Existencias from './paginas/Existencias.jsx'
import MovimientoProducto from './paginas/MovimientoProducto.jsx'
import Proveedores from './paginas/Proveedores.jsx'
import OrdenesCompra from './paginas/OrdenesCompra.jsx'
import OrdenCompra from './paginas/OrdenCompra.jsx'
import RecepcionDirecta from './paginas/RecepcionDirecta.jsx'
import ListasPrecios from './paginas/ListasPrecios.jsx'
import ListaPrecios from './paginas/ListaPrecios.jsx'
import SurtidoSucursal from './paginas/SurtidoSucursal.jsx'
import Clientes from './paginas/Clientes.jsx'
import Cliente from './paginas/Cliente.jsx'
import SolicitudesAcceso from './paginas/SolicitudesAcceso.jsx'
import Pedidos from './paginas/Pedidos.jsx'
import Pedido from './paginas/Pedido.jsx'
import Logistica from './paginas/Logistica.jsx'
import Usuarios from './paginas/Usuarios.jsx'
import CambiarPassword from './paginas/CambiarPassword.jsx'
import Organizacion from './paginas/Organizacion.jsx'
import { SesionContexto } from './sesion.js'
import './App.css'
import './layout/layout.css'

const ROLES_ADMINISTRADORES = ['ADMINISTRADOR', 'ADMINISTRACION']

function App() {
  const [user, setUser] = useState(null)
  const [identifier, setIdentifier] = useState('')
  const [password, setPassword] = useState('')
  const [loading, setLoading] = useState(true)
  const [submitting, setSubmitting] = useState(false)
  const [error, setError] = useState('')
  const [pendiente, setPendiente] = useState(false)

  useEffect(() => {
    let mounted = true

    restoreSession()
      .then((restoredUser) => {
        if (mounted) {
          setUser(restoredUser)
          setPendiente(Boolean(restoredUser) && credencialPendiente())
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

  const sesion = useMemo(
    () => ({
      user,
      puedeAdministrar: user ? ROLES_ADMINISTRADORES.includes(user.codigoRol) : false,
    }),
    [user],
  )

  async function handleSubmit(event) {
    event.preventDefault()
    setSubmitting(true)
    setError('')

    try {
      setUser(await login(identifier, password))
      setPendiente(credencialPendiente())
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
      setPendiente(false)
    } catch (requestError) {
      setError(requestError.message)
    } finally {
      setSubmitting(false)
    }
  }

  /**
   * Después del cambio obligatorio hay que renovar: el token vigente todavía
   * lleva el claim que marca la credencial como pendiente, y sin renovarlo el
   * backend seguiría rechazando todo.
   */
  async function completarCambioObligatorio() {
    setUser(await restoreSession())
    setPendiente(credencialPendiente())
  }

  if (loading) {
    return (
      <main className="application-shell">
        <p className="status">Recuperando sesión.</p>
      </main>
    )
  }

  if (!user) {
    return (
      <main className="application-shell">
        <header className="application-header">
          <span className="product-mark">D</span>
          <div>
            <p className="eyebrow">Distribuidora</p>
            <h1>Centro de operaciones</h1>
          </div>
        </header>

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
      </main>
    )
  }

  // Con una credencial temporal sin cambiar, el backend rechaza todo endpoint
  // que no sea el cambio de password o el cierre de sesión. Mostrar el resto de
  // la aplicación produciría una pantalla llena de errores sin explicación.
  if (pendiente) {
    return (
      <CambiarPassword
        obligatorio
        onCambiado={completarCambioObligatorio}
        onCerrarSesion={endSession}
      />
    )
  }

  return (
    <SesionContexto.Provider value={sesion}>
      <Routes>
        <Route element={<Layout onCerrarSesion={endSession} ocupado={submitting} />}>
          <Route path="/" element={<Panel />} />
          <Route path="/catalogo/categorias" element={<Categorias />} />
          <Route path="/catalogo/marcas" element={<Marcas />} />
          <Route path="/catalogo/productos" element={<Productos />} />
          <Route path="/catalogo/productos/:idProducto" element={<Producto />} />
          <Route path="/inventario/existencias" element={<Existencias />} />
          <Route path="/inventario/:idProducto/:idDeposito" element={<MovimientoProducto />} />
          <Route path="/compras/proveedores" element={<Proveedores />} />
          <Route path="/compras/ordenes" element={<OrdenesCompra />} />
          <Route path="/compras/ordenes/:idOrden" element={<OrdenCompra />} />
          <Route path="/compras/recepciones/directa" element={<RecepcionDirecta />} />
          <Route path="/precios/listas" element={<ListasPrecios />} />
          <Route path="/precios/listas/:idLista" element={<ListaPrecios />} />
          <Route path="/precios/sucursales" element={<SurtidoSucursal />} />
          <Route path="/comercial/clientes" element={<Clientes />} />
          <Route path="/comercial/clientes/:idCliente" element={<Cliente />} />
          <Route path="/comercial/accesos" element={<SolicitudesAcceso />} />
          <Route path="/comercial/pedidos" element={<Pedidos />} />
          <Route path="/comercial/pedidos/:idPedido" element={<Pedido />} />
          <Route path="/logistica/pedidos" element={<Logistica />} />
          <Route path="/administracion/usuarios" element={<Usuarios />} />
          <Route path="/cuenta/password" element={<CambiarPassword />} />
          <Route path="/organizacion" element={<Organizacion />} />
          <Route path="*" element={<Navigate to="/" replace />} />
        </Route>
      </Routes>
    </SesionContexto.Provider>
  )
}

export default App
