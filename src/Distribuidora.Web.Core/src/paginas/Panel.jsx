import { Link } from 'react-router-dom'
import { catalogo } from '../catalogoClient.js'
import { Cargando, Mensaje } from '../components/Ui.jsx'
import { useRecurso } from '../hooks/useRecurso.js'
import { useSesion } from '../sesion.js'

export default function Panel() {
  const { user, puedeAdministrar } = useSesion()
  const productos = useRecurso(() => catalogo.productos.buscar({ numero: 1, tamano: 1 }))
  const borradores = useRecurso(() => catalogo.productos.buscar({ estado: 'BORRADOR', numero: 1, tamano: 1 }))
  const activos = useRecurso(() => catalogo.productos.buscar({ estado: 'ACTIVO', numero: 1, tamano: 1 }))

  const cargando = productos.cargando || borradores.cargando || activos.cargando
  const error = productos.error || borradores.error || activos.error

  return (
    <section>
      <header className="pagina-encabezado">
        <div>
          <p className="eyebrow">Sesión activa</p>
          <h2>{user.nombreUsuario}</h2>
          <p className="role">{user.email}</p>
        </div>
      </header>

      <Mensaje error={error} />

      {cargando ? (
        <Cargando>Consultando el catálogo.</Cargando>
      ) : (
        <div className="tarjetas">
          <article className="tarjeta">
            <p className="eyebrow">Productos</p>
            <strong className="tarjeta-numero">{productos.datos?.total ?? 0}</strong>
            <Link to="/catalogo/productos">Ver catálogo</Link>
          </article>
          <article className="tarjeta">
            <p className="eyebrow">En borrador</p>
            <strong className="tarjeta-numero">{borradores.datos?.total ?? 0}</strong>
            <Link to="/catalogo/productos?estado=BORRADOR">Completar configuración</Link>
          </article>
          <article className="tarjeta">
            <p className="eyebrow">Activos</p>
            <strong className="tarjeta-numero">{activos.datos?.total ?? 0}</strong>
            <Link to="/catalogo/productos?estado=ACTIVO">Ver activos</Link>
          </article>
        </div>
      )}

      {!puedeAdministrar && (
        <p className="ayuda">
          Tu perfil consulta el catálogo pero no lo modifica. Las acciones de alta y edición
          quedan reservadas a administración.
        </p>
      )}
    </section>
  )
}
