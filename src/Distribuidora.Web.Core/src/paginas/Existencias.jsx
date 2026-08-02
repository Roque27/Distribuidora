import { Link, useSearchParams } from 'react-router-dom'
import { inventario, organizacion } from '../inventarioClient.js'
import { Campo, Cargando, Mensaje, Tabla } from '../components/Ui.jsx'
import { useRecurso } from '../hooks/useRecurso.js'

export default function Existencias() {
  const [parametros, setParametros] = useSearchParams()
  const idDeposito = parametros.get('idDeposito') ?? ''

  const depositos = useRecurso(() => organizacion.depositos())
  const existencias = useRecurso(
    () => inventario.existencias({ idDeposito: idDeposito === '' ? null : idDeposito }),
    [idDeposito],
  )

  const columnas = [
    {
      clave: 'producto',
      titulo: 'Producto',
      render: (f) => (
        <Link to={`/inventario/${f.idProducto}/${f.idDeposito}`}>{f.nombreProducto}</Link>
      ),
    },
    { clave: 'codigo', titulo: 'Código', render: (f) => <code>{f.codigoProducto}</code> },
    { clave: 'deposito', titulo: 'Depósito', render: (f) => <code>{f.codigoDeposito}</code> },
    {
      clave: 'cantidad',
      titulo: 'Existencia',
      render: (f) => (
        <strong>
          {Number(f.cantidad)} {f.simboloUnidadBase}
        </strong>
      ),
    },
  ]

  return (
    <section>
      <header className="pagina-encabezado">
        <div>
          <p className="eyebrow">Inventario</p>
          <h2>Existencias</h2>
          <p className="ayuda">
            Las cantidades están en la unidad base de cada producto. El saldo no se edita: cambia
            solo como consecuencia de un movimiento.
          </p>
        </div>
      </header>

      <Mensaje error={existencias.error || depositos.error} />

      <form className="formulario-fila" onSubmit={(e) => e.preventDefault()}>
        <Campo etiqueta="Depósito" id="ex-deposito">
          <select
            id="ex-deposito"
            value={idDeposito}
            onChange={(e) => {
              const siguiente = new URLSearchParams(parametros)
              if (e.target.value === '') {
                siguiente.delete('idDeposito')
              } else {
                siguiente.set('idDeposito', e.target.value)
              }
              setParametros(siguiente)
            }}
          >
            <option value="">Todos</option>
            {(depositos.datos ?? []).map((d) => (
              <option key={d.idDeposito} value={d.idDeposito}>{d.nombre}</option>
            ))}
          </select>
        </Campo>
      </form>

      {existencias.cargando ? (
        <Cargando />
      ) : (
        <Tabla
          columnas={columnas}
          filas={existencias.datos ?? []}
          clave={(f) => `${f.idProducto}-${f.idDeposito}`}
          vacio="Todavía no hay existencias registradas."
        />
      )}
    </section>
  )
}
