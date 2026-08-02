import { useEffect } from 'react'

export function Mensaje({ error, exito }) {
  if (!error && !exito) {
    return null
  }

  return error ? (
    <p className="form-error" role="alert">{error}</p>
  ) : (
    <p className="form-success" role="status">{exito}</p>
  )
}

export function Cargando({ children = 'Cargando.' }) {
  return <p className="status">{children}</p>
}

export function Tabla({ columnas, filas, clave, vacio = 'Sin resultados.' }) {
  if (filas.length === 0) {
    return <p className="status">{vacio}</p>
  }

  return (
    <div className="tabla-contenedor">
      <table className="tabla">
        <thead>
          <tr>
            {columnas.map((columna) => (
              <th key={columna.clave} scope="col">{columna.titulo}</th>
            ))}
          </tr>
        </thead>
        <tbody>
          {filas.map((fila) => (
            <tr key={clave(fila)}>
              {columnas.map((columna) => (
                <td key={columna.clave}>{columna.render(fila)}</td>
              ))}
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}

export function Paginacion({ pagina, onCambiar }) {
  if (!pagina || pagina.total === 0) {
    return null
  }

  const ultima = Math.max(1, Math.ceil(pagina.total / pagina.tamano))
  const desde = (pagina.numero - 1) * pagina.tamano + 1
  const hasta = Math.min(pagina.total, pagina.numero * pagina.tamano)

  return (
    <nav className="paginacion" aria-label="Paginación">
      <button type="button" onClick={() => onCambiar(pagina.numero - 1)} disabled={pagina.numero <= 1}>
        Anterior
      </button>
      <span>{desde}-{hasta} de {pagina.total}</span>
      <button type="button" onClick={() => onCambiar(pagina.numero + 1)} disabled={pagina.numero >= ultima}>
        Siguiente
      </button>
    </nav>
  )
}

export function Campo({ etiqueta, id, children, ayuda }) {
  return (
    <div className="campo">
      <label htmlFor={id}>{etiqueta}</label>
      {children}
      {ayuda && <p className="ayuda">{ayuda}</p>}
    </div>
  )
}

export function Casilla({ etiqueta, id, checked, onChange, disabled }) {
  return (
    <label className="casilla" htmlFor={id}>
      <input id={id} type="checkbox" checked={checked} onChange={(e) => onChange(e.target.checked)} disabled={disabled} />
      <span>{etiqueta}</span>
    </label>
  )
}

/**
 * Confirmación explícita para las operaciones que cambian el estado de un
 * registro con historial. No hay borrado físico en el catálogo, así que la
 * confirmación cubre inactivar y reactivar.
 */
export function Confirmacion({ abierto, titulo, detalle, onConfirmar, onCancelar }) {
  useEffect(() => {
    if (!abierto) {
      return undefined
    }

    function alPresionar(evento) {
      if (evento.key === 'Escape') {
        onCancelar()
      }
    }

    window.addEventListener('keydown', alPresionar)
    return () => window.removeEventListener('keydown', alPresionar)
  }, [abierto, onCancelar])

  if (!abierto) {
    return null
  }

  return (
    <div className="modal-fondo" role="presentation" onClick={onCancelar}>
      <div className="modal" role="dialog" aria-modal="true" aria-label={titulo} onClick={(e) => e.stopPropagation()}>
        <h3>{titulo}</h3>
        {detalle && <p>{detalle}</p>}
        <div className="actions">
          <button type="button" onClick={onConfirmar}>Confirmar</button>
          <button type="button" className="quiet-action" onClick={onCancelar}>Cancelar</button>
        </div>
      </div>
    </div>
  )
}
