import { NavLink, Outlet } from 'react-router-dom'
import { useSesion } from '../sesion.js'

const NAVEGACION = [
  { a: '/', titulo: 'Panel', exacto: true },
  { a: '/inventario/existencias', titulo: 'Existencias' },
  { a: '/catalogo/productos', titulo: 'Productos' },
  { a: '/catalogo/categorias', titulo: 'Categorías' },
  { a: '/catalogo/marcas', titulo: 'Marcas' },
  { a: '/compras/ordenes', titulo: 'Órdenes de compra' },
  { a: '/compras/recepciones/directa', titulo: 'Recepción directa' },
  { a: '/compras/proveedores', titulo: 'Proveedores' },
  { a: '/precios/listas', titulo: 'Listas de precios' },
  { a: '/precios/sucursales', titulo: 'Surtido por sucursal' },
  { a: '/comercial/pedidos', titulo: 'Pedidos' },
  { a: '/logistica/pedidos', titulo: 'Logística' },
  { a: '/comercial/clientes', titulo: 'Clientes' },
  { a: '/comercial/accesos', titulo: 'Acceso al portal', soloAdministracion: true },
  { a: '/organizacion', titulo: 'Organización' },
  { a: '/administracion/usuarios', titulo: 'Usuarios', soloAdministracion: true },
  { a: '/cuenta/password', titulo: 'Mi password' },
]

export default function Layout({ onCerrarSesion, ocupado }) {
  const { user, puedeAdministrar } = useSesion()

  return (
    <div className="app-layout">
      <header className="app-topbar">
        <div className="marca">
          <span className="product-mark">D</span>
          <div>
            <p className="eyebrow">Distribuidora</p>
            <strong>Centro de operaciones</strong>
          </div>
        </div>

        <div className="sesion-actual">
          <div>
            <strong>{user.nombreUsuario}</strong>
            <span className="role">{user.codigoRol}{puedeAdministrar ? '' : ' · solo consulta'}</span>
          </div>
          <button type="button" onClick={() => onCerrarSesion(false)} disabled={ocupado}>
            Cerrar sesión
          </button>
        </div>
      </header>

      <div className="app-cuerpo">
        <nav className="app-nav" aria-label="Secciones">
          {NAVEGACION.filter((entrada) => !entrada.soloAdministracion || puedeAdministrar).map((entrada) => (
            <NavLink
              key={entrada.a}
              to={entrada.a}
              end={entrada.exacto}
              className={({ isActive }) => (isActive ? 'nav-item nav-item-activo' : 'nav-item')}
            >
              {entrada.titulo}
            </NavLink>
          ))}
        </nav>

        <main className="app-contenido">
          <Outlet />
        </main>
      </div>
    </div>
  )
}
