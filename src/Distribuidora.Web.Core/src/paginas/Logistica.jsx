import { useState } from 'react'
import { Link } from 'react-router-dom'
import { organizacion } from '../inventarioClient.js'
import { ETAPAS, logistica } from '../logisticaClient.js'
import {
  claseEstado,
  ESTADOS_PEDIDO,
  formatearCantidad,
  formatearFecha,
  formatearImporte,
  pedidos,
} from '../pedidosClient.js'
import { Campo, Cargando, Mensaje, Paginacion, Tabla } from '../components/Ui.jsx'
import { useRecurso } from '../hooks/useRecurso.js'

/**
 * Bandejas operativas del ciclo logístico.
 *
 * Una sola pantalla con una pestaña por etapa, y no una por etapa: quien opera
 * el depósito termina de preparar y sigue con el despacho, y el pedido que
 * avanza cambia de pestaña sin cambiar de lugar.
 *
 * El pedido no se abre para operarlo. Cada fila trae la acción de su etapa
 * porque el trabajo es en lote: aprobar veinte pedidos entrando y saliendo de la
 * ficha de cada uno es el mismo trabajo veinte veces.
 */
export default function Logistica() {
  const [etapa, setEtapa] = useState(ETAPAS[0])
  const [idSucursal, setIdSucursal] = useState('')
  const [pagina, setPagina] = useState(1)

  const [error, setError] = useState('')
  const [mensaje, setMensaje] = useState('')
  const [enviando, setEnviando] = useState(false)

  // Qué pedido tiene abierto el panel de aprobación. Uno solo: elegir depósito
  // es una decisión por pedido y dos paneles abiertos invitan a confundirlos.
  const [aprobando, setAprobando] = useState(null)
  const [faltantes, setFaltantes] = useState([])

  const sucursales = useRecurso(() => organizacion.sucursales(), [])

  const bandeja = useRecurso(
    () =>
      pedidos.buscar({
        estado: etapa.estados,
        idSucursal: idSucursal || undefined,
        pagina,
        tamano: 25,
      }),
    [etapa.clave, idSucursal, pagina],
  )

  async function operar(accion, textoExito) {
    setEnviando(true)
    setError('')
    setMensaje('')
    setFaltantes([])

    try {
      await accion()
      setMensaje(textoExito)
      setAprobando(null)
      bandeja.recargar()
    } catch (fallo) {
      setError(fallo.message)

      // El detalle de faltantes es la mitad del mensaje: sin él, "no alcanza el
      // stock" obliga a ir a buscar de qué producto y por cuánto.
      setFaltantes(fallo.faltantes ?? [])
    } finally {
      setEnviando(false)
    }
  }

  return (
    <section>
      <header className="pagina-encabezado">
        <div>
          <p className="eyebrow">Logística</p>
          <h2>Ciclo del pedido</h2>
          <p className="ayuda">{etapa.ayuda}</p>
        </div>
      </header>

      <nav className="acciones-fila" aria-label="Etapas">
        {ETAPAS.map((opcion) => (
          <button
            key={opcion.clave}
            type="button"
            className={opcion.clave === etapa.clave ? '' : 'quiet-action'}
            onClick={() => {
              setEtapa(opcion)
              setPagina(1)
              setAprobando(null)
              setFaltantes([])
              setMensaje('')
              setError('')
            }}
          >
            {opcion.titulo}
          </button>
        ))}
      </nav>

      <Mensaje error={error || bandeja.error || sucursales.error} exito={mensaje} />

      {faltantes.length > 0 && (
        <div className="formulario-panel">
          <p className="form-error" role="alert">Falta mercadería para reservar:</p>
          <ul className="ayuda">
            {faltantes.map((faltante) => (
              <li key={faltante.idProducto}>
                {faltante.codigoProducto} · {faltante.nombreProducto}: se piden{' '}
                {formatearCantidad(faltante.requerido)} y hay{' '}
                {formatearCantidad(faltante.disponible)} disponibles.
              </li>
            ))}
          </ul>
          <p className="ayuda">
            Se puede reponer y volver a aprobar, o proponerle al cliente una versión reducida con
            lo que sí hay.
          </p>
        </div>
      )}

      <form className="formulario-fila" onSubmit={(e) => e.preventDefault()}>
        <Campo etiqueta="Sucursal" id="lo-sucursal">
          <select
            id="lo-sucursal"
            value={idSucursal}
            onChange={(e) => {
              setIdSucursal(e.target.value)
              setPagina(1)
            }}
          >
            <option value="">Todas</option>
            {(sucursales.datos ?? []).map((sucursal) => (
              <option key={sucursal.idSucursal} value={sucursal.idSucursal}>
                {sucursal.nombre}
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
                  <Link to={`/comercial/pedidos/${f.idPedido}`}>{f.numero ?? 'sin número'}</Link>
                ),
              },
              { clave: 'cliente', titulo: 'Cliente', render: (f) => f.razonSocial },
              { clave: 'sucursal', titulo: 'Sucursal', render: (f) => f.nombreSucursal },
              { clave: 'fecha', titulo: 'Fecha', render: (f) => formatearFecha(f.fechaDocumento) },
              { clave: 'total', titulo: 'Total', render: (f) => formatearImporte(f.total) },
              {
                clave: 'estado',
                titulo: 'Estado',
                render: (f) => (
                  <span className={claseEstado(f.estado)}>
                    {ESTADOS_PEDIDO[f.estado] ?? f.estado}
                  </span>
                ),
              },
              {
                clave: 'acciones',
                titulo: 'Acciones',
                render: (f) => (
                  <Acciones
                    pedido={f}
                    enviando={enviando}
                    operar={operar}
                    onAprobar={() => {
                      setAprobando(f)
                      setFaltantes([])
                    }}
                  />
                ),
              },
            ]}
            filas={bandeja.datos?.elementos ?? []}
            clave={(f) => f.idPedido}
            vacio="No hay pedidos esperando en esta etapa."
          />
          <Paginacion pagina={bandeja.datos} onCambiar={setPagina} />
        </>
      )}

      {aprobando && (
        <PanelAprobacion
          pedido={aprobando}
          enviando={enviando}
          operar={operar}
          onCerrar={() => setAprobando(null)}
        />
      )}
    </section>
  )
}

function Acciones({ pedido, enviando, operar, onAprobar }) {
  if (pedido.estado === 'INGRESADO') {
    return (
      <button type="button" disabled={enviando} onClick={onAprobar}>
        Aprobar
      </button>
    )
  }

  if (pedido.estado === 'APROBADO') {
    return (
      <button
        type="button"
        disabled={enviando}
        onClick={() =>
          operar(
            () => logistica.iniciarPreparacion(pedido.idPedido),
            `${pedido.numero} pasó a preparación.`,
          )
        }
      >
        Empezar a preparar
      </button>
    )
  }

  if (pedido.estado === 'EN_PREPARACION') {
    return (
      <button
        type="button"
        disabled={enviando}
        onClick={() =>
          operar(
            () => logistica.confirmarPreparacion(pedido.idPedido),
            `${pedido.numero} quedó preparado.`,
          )
        }
      >
        Confirmar preparación
      </button>
    )
  }

  if (pedido.estado === 'PREPARADO') {
    return (
      <button
        type="button"
        disabled={enviando}
        onClick={() =>
          operar(
            () => logistica.despachar(pedido.idPedido),
            `${pedido.numero} despachado. Los egresos ya están registrados.`,
          )
        }
      >
        Despachar
      </button>
    )
  }

  // Un ajuste pendiente lo responde el creador del pedido, no el depósito. La
  // bandeja lo muestra para saber qué está esperando, y nada más.
  return <span className="ayuda">Esperando al cliente</span>
}

/**
 * Elegir depósito es la decisión de la aprobación: la reserva definitiva
 * pertenece a uno solo, así que si el stock está repartido hay que consolidarlo
 * con transferencias internas antes de aprobar.
 */
function PanelAprobacion({ pedido, enviando, operar, onCerrar }) {
  const depositos = useRecurso(
    () => organizacion.depositos(pedido.idSucursal),
    [pedido.idSucursal],
  )

  const [idDeposito, setIdDeposito] = useState('')
  const activos = (depositos.datos ?? []).filter((deposito) => deposito.activo)

  return (
    <div className="formulario-panel">
      <h3>Aprobar {pedido.numero}</h3>
      <p className="ayuda">
        {pedido.razonSocial} · {pedido.nombreSucursal} · {formatearImporte(pedido.total)}
      </p>

      <div className="formulario-grilla">
        <Campo
          etiqueta="Depósito"
          id="ap-deposito"
          ayuda="Desde acá se prepara y se despacha. La reserva pertenece a un solo depósito."
        >
          <select
            id="ap-deposito"
            value={idDeposito}
            onChange={(e) => setIdDeposito(e.target.value)}
            disabled={depositos.cargando}
            required
          >
            <option value="">Elegir</option>
            {activos.map((deposito) => (
              <option key={deposito.idDeposito} value={deposito.idDeposito}>
                {deposito.nombre}
              </option>
            ))}
          </select>
        </Campo>
      </div>

      <Mensaje error={depositos.error} />

      {!depositos.cargando && activos.length === 0 && (
        <p className="form-error" role="alert">
          La sucursal no tiene depósitos activos. Hay que habilitar uno antes de poder aprobar.
        </p>
      )}

      <div className="acciones-formulario">
        <button
          type="button"
          disabled={enviando || !idDeposito}
          onClick={() =>
            operar(
              () => logistica.aprobar(pedido.idPedido, Number(idDeposito)),
              `${pedido.numero} aprobado. La mercadería quedó reservada.`,
            )
          }
        >
          Aprobar reservando
        </button>
        {/*
          Proponer es la salida cuando no alcanza el stock: ofrece la cantidad
          más grande que siga siendo vendible por renglón y la reserva 24 horas
          para que nadie se la lleve mientras el cliente decide.
        */}
        <button
          type="button"
          className="quiet-action"
          disabled={enviando || !idDeposito}
          onClick={() =>
            operar(
              () => logistica.proponer(pedido.idPedido, Number(idDeposito)),
              `Se le propuso a ${pedido.razonSocial} una versión reducida de ${pedido.numero}.`,
            )
          }
        >
          Proponer una versión reducida
        </button>
        <button type="button" className="quiet-action" onClick={onCerrar}>
          Volver
        </button>
      </div>
    </div>
  )
}
