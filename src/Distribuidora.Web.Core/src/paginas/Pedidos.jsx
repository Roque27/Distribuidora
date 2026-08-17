import { useState } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { clientes } from '../clientesClient.js'
import {
  claseEstado,
  ESTADOS_PEDIDO,
  ETIQUETAS_CANAL,
  formatearFecha,
  formatearImporte,
  pedidos,
} from '../pedidosClient.js'
import { Campo, Cargando, Mensaje, Paginacion, Tabla } from '../components/Ui.jsx'
import { useRecurso } from '../hooks/useRecurso.js'

export default function Pedidos() {
  const navegar = useNavigate()

  const [numero, setNumero] = useState('')
  const [estado, setEstado] = useState('')
  const [pagina, setPagina] = useState(1)
  const [abriendo, setAbriendo] = useState(false)
  const [error, setError] = useState('')

  const bandeja = useRecurso(
    () => pedidos.buscar({ numero, estado, pagina, tamano: 25 }),
    [numero, estado, pagina],
  )

  return (
    <section>
      <header className="pagina-encabezado">
        <div>
          <p className="eyebrow">Comercial</p>
          <h2>Pedidos</h2>
          <p className="ayuda">
            Un borrador no tiene número y no reserva stock. Confirmarlo lo numera, congela una
            instantánea de precios y datos, y lo deja ingresado. De ahí en adelante el pedido se
            opera desde <Link to="/logistica/pedidos">Logística</Link>: aprobar reserva la
            mercadería y la saca de lo disponible.
          </p>
        </div>
        <button type="button" onClick={() => setAbriendo(true)}>
          Nuevo pedido
        </button>
      </header>

      <Mensaje error={error || bandeja.error} />

      {abriendo && (
        <AperturaPedido
          onCerrar={() => setAbriendo(false)}
          onAbierto={(idPedido) => navegar(`/comercial/pedidos/${idPedido}`)}
          onError={setError}
        />
      )}

      <form className="formulario-fila" onSubmit={(e) => e.preventDefault()}>
        <Campo etiqueta="Número" id="pe-numero">
          <input
            id="pe-numero"
            value={numero}
            onChange={(e) => {
              setNumero(e.target.value)
              setPagina(1)
            }}
            placeholder="PED-00000001"
          />
        </Campo>
        <Campo etiqueta="Estado" id="pe-estado">
          <select
            id="pe-estado"
            value={estado}
            onChange={(e) => {
              setEstado(e.target.value)
              setPagina(1)
            }}
          >
            <option value="">Todos</option>
            {Object.entries(ESTADOS_PEDIDO).map(([clave, etiqueta]) => (
              <option key={clave} value={clave}>
                {etiqueta}
              </option>
            ))}
          </select>
        </Campo>
      </form>

      {bandeja.cargando ? (
        <Cargando />
      ) : (
        <>
          <Tabla
            columnas={[
              {
                clave: 'numero',
                titulo: 'Número',
                render: (f) => (
                  <Link to={`/comercial/pedidos/${f.idPedido}`}>
                    {f.numero ?? <span className="ayuda">sin número</span>}
                  </Link>
                ),
              },
              { clave: 'cliente', titulo: 'Cliente', render: (f) => f.razonSocial },
              { clave: 'sucursal', titulo: 'Sucursal', render: (f) => f.nombreSucursal },
              { clave: 'canal', titulo: 'Canal', render: (f) => ETIQUETAS_CANAL[f.canal] ?? f.canal },
              { clave: 'creador', titulo: 'Cargado por', render: (f) => f.nombreCreador },
              { clave: 'fecha', titulo: 'Fecha', render: (f) => formatearFecha(f.fechaDocumento) },
              { clave: 'total', titulo: 'Total', render: (f) => formatearImporte(f.total) },
              {
                clave: 'estado',
                titulo: 'Estado',
                render: (f) => (
                  <span className={claseEstado(f.estado)}>{ESTADOS_PEDIDO[f.estado] ?? f.estado}</span>
                ),
              },
            ]}
            filas={bandeja.datos?.elementos ?? []}
            clave={(f) => f.idPedido}
            vacio="No hay pedidos para ese filtro."
          />
          <Paginacion pagina={bandeja.datos} onCambiar={setPagina} />
        </>
      )}
    </section>
  )
}

/**
 * Elegir cliente y sucursal es lo único que hace falta para empezar. Si ese
 * comercio ya tiene un borrador abierto de este usuario, el backend devuelve ese
 * en lugar de crear otro.
 */
function AperturaPedido({ onCerrar, onAbierto, onError }) {
  const [texto, setTexto] = useState('')
  const [idCliente, setIdCliente] = useState('')
  const [idSucursal, setIdSucursal] = useState('')
  const [enviando, setEnviando] = useState(false)

  const encontrados = useRecurso(
    () => clientes.buscar({ texto, activo: true, tamano: 25 }),
    [texto],
  )

  const sucursales = useRecurso(
    () => (idCliente ? clientes.sucursales(idCliente) : Promise.resolve([])),
    [idCliente],
  )

  const habilitadas = (sucursales.datos ?? []).filter((sucursal) => sucursal.activo)

  async function abrir(evento) {
    evento.preventDefault()
    setEnviando(true)
    onError('')

    try {
      const abierto = await pedidos.abrir({
        idCliente: Number(idCliente),
        idSucursal: Number(idSucursal),
      })
      onAbierto(abierto.idPedido)
    } catch (fallo) {
      onError(fallo.message)
      setEnviando(false)
    }
  }

  return (
    <form className="formulario-panel" onSubmit={abrir}>
      <h3>Nuevo pedido</h3>
      <div className="formulario-grilla">
        <Campo etiqueta="Buscar cliente" id="ap-texto">
          <input
            id="ap-texto"
            value={texto}
            onChange={(e) => {
              setTexto(e.target.value)
              setIdCliente('')
              setIdSucursal('')
            }}
            placeholder="Razón social, código o identificación"
          />
        </Campo>
        <Campo etiqueta="Cliente" id="ap-cliente">
          <select
            id="ap-cliente"
            value={idCliente}
            onChange={(e) => {
              setIdCliente(e.target.value)
              setIdSucursal('')
            }}
            required
          >
            <option value="">Elegir</option>
            {(encontrados.datos?.elementos ?? []).map((fila) => (
              <option key={fila.cliente.idCliente} value={fila.cliente.idCliente}>
                {fila.cliente.codigo} · {fila.cliente.razonSocial}
              </option>
            ))}
          </select>
        </Campo>
        <Campo
          etiqueta="Sucursal"
          id="ap-sucursal"
          ayuda="Un pedido pertenece a una sola sucursal y nunca mezcla dos."
        >
          <select
            id="ap-sucursal"
            value={idSucursal}
            onChange={(e) => setIdSucursal(e.target.value)}
            disabled={!idCliente || sucursales.cargando}
            required
          >
            <option value="">Elegir</option>
            {habilitadas.map((sucursal) => (
              <option key={sucursal.idSucursal} value={sucursal.idSucursal}>
                {sucursal.nombreSucursal}
                {sucursal.esPrincipal ? ' (principal)' : ''}
              </option>
            ))}
          </select>
        </Campo>
      </div>

      <Mensaje error={encontrados.error || sucursales.error} />

      {idCliente && !sucursales.cargando && habilitadas.length === 0 && (
        <p className="ayuda">
          El cliente no tiene sucursales habilitadas. Hay que habilitarle una desde su ficha antes
          de poder pedirle.
        </p>
      )}

      <div className="acciones-formulario">
        <button type="submit" disabled={enviando || !idCliente || !idSucursal}>
          Empezar
        </button>
        <button type="button" className="quiet-action" onClick={onCerrar}>Cancelar</button>
      </div>
    </form>
  )
}
