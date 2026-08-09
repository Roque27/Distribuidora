import { useState } from 'react'
import { Link } from 'react-router-dom'
import { avisosDeCliente, clientes } from '../clientesClient.js'
import { organizacion } from '../inventarioClient.js'
import { precios } from '../preciosClient.js'
import { Campo, Cargando, Confirmacion, Mensaje, Paginacion, Tabla } from '../components/Ui.jsx'
import { useRecurso } from '../hooks/useRecurso.js'
import { useSesion } from '../sesion.js'

const VACIO = {
  codigo: '',
  razonSocial: '',
  nombreComercial: '',
  tipoIdentificacion: '',
  numeroIdentificacion: '',
  idLista: '',
  idSucursalPrincipal: '',
}

export default function Clientes() {
  const { puedeAdministrar } = useSesion()
  const [texto, setTexto] = useState('')
  const [activo, setActivo] = useState('')
  const [numero, setNumero] = useState(1)

  const pagina = useRecurso(
    () => clientes.buscar({ texto, activo, numero, tamano: 25 }),
    [texto, activo, numero],
  )
  const listas = useRecurso(() => precios.listas.listar(true), [])
  const sucursales = useRecurso(() => organizacion.sucursales(), [])

  const [editando, setEditando] = useState(null)
  const [formulario, setFormulario] = useState(VACIO)
  const [confirmacion, setConfirmacion] = useState(null)
  const [mensaje, setMensaje] = useState('')
  const [error, setError] = useState('')
  const [enviando, setEnviando] = useState(false)

  async function operar(accion, textoExito) {
    setEnviando(true)
    setError('')
    setMensaje('')

    try {
      await accion()
      setMensaje(textoExito)
      pagina.recargar()
      return true
    } catch (fallo) {
      setError(fallo.message)
      return false
    } finally {
      setEnviando(false)
    }
  }

  function abrirAlta() {
    setEditando('nuevo')
    setFormulario({
      ...VACIO,
      idLista: listas.datos?.find((lista) => lista.esPredeterminada)?.idLista ?? '',
      idSucursalPrincipal: sucursales.datos?.[0]?.idSucursal ?? '',
    })
  }

  async function guardar(evento) {
    evento.preventDefault()

    const datos = {
      codigo: formulario.codigo,
      razonSocial: formulario.razonSocial,
      nombreComercial: formulario.nombreComercial || null,
      tipoIdentificacion: formulario.tipoIdentificacion || null,
      numeroIdentificacion: formulario.numeroIdentificacion || null,
      idLista: Number(formulario.idLista),
      idSucursalPrincipal: Number(formulario.idSucursalPrincipal),
    }

    const guardado = await operar(
      () => (editando === 'nuevo' ? clientes.crear(datos) : clientes.actualizar(editando, datos)),
      editando === 'nuevo'
        ? 'Cliente creado. Su sucursal principal ya quedó habilitada.'
        : 'Cliente actualizado.',
    )

    if (guardado) {
      setEditando(null)
    }
  }

  async function resolverConfirmacion() {
    const { cliente, activar } = confirmacion
    setConfirmacion(null)

    await operar(
      () => (activar ? clientes.activar(cliente.idCliente) : clientes.inactivar(cliente.idCliente)),
      activar
        ? 'Cliente reactivado.'
        : 'Cliente inactivado. No origina pedidos nuevos; su historial se conserva.',
    )
  }

  const columnas = [
    { clave: 'codigo', titulo: 'Código', render: (f) => <code>{f.cliente.codigo}</code> },
    {
      clave: 'razon',
      titulo: 'Razón social',
      render: (f) => (
        <>
          <Link to={`/comercial/clientes/${f.cliente.idCliente}`}>{f.cliente.razonSocial}</Link>
          {f.cliente.nombreComercial && <div className="ayuda">{f.cliente.nombreComercial}</div>}
        </>
      ),
    },
    {
      clave: 'identificacion',
      titulo: 'Identificación',
      render: (f) =>
        f.cliente.numeroIdentificacion
          ? `${f.cliente.tipoIdentificacion} ${f.cliente.numeroIdentificacion}`
          : '—',
    },
    { clave: 'lista', titulo: 'Lista', render: (f) => f.nombreLista },
    {
      clave: 'sucursales',
      titulo: 'Sucursales',
      render: (f) => (
        <>
          {f.sucursalPrincipal ?? '—'}
          {f.sucursalesHabilitadas > 1 && (
            <div className="ayuda">y {f.sucursalesHabilitadas - 1} más</div>
          )}
        </>
      ),
    },
    { clave: 'vendedor', titulo: 'Vendedor', render: (f) => f.vendedor ?? '—' },
    {
      clave: 'estado',
      titulo: 'Estado',
      render: (f) => {
        const avisos = avisosDeCliente(f)
        return (
          <div className="acciones-fila">
            <span className={f.cliente.activo ? 'etiqueta etiqueta-activo' : 'etiqueta etiqueta-inactivo'}>
              {f.cliente.activo ? 'activo' : 'inactivo'}
            </span>
            {avisos.length > 0 && (
              <span className="etiqueta etiqueta-borrador" title={avisos.join(' ')}>
                {avisos.length === 1 ? '1 aviso' : `${avisos.length} avisos`}
              </span>
            )}
          </div>
        )
      },
    },
  ]

  if (puedeAdministrar) {
    columnas.push({
      clave: 'acciones',
      titulo: 'Acciones',
      render: (f) => (
        <div className="acciones-fila">
          <button
            type="button"
            className="quiet-action"
            disabled={enviando}
            onClick={() => {
              setEditando(f.cliente.idCliente)
              setFormulario({
                codigo: f.cliente.codigo,
                razonSocial: f.cliente.razonSocial,
                nombreComercial: f.cliente.nombreComercial ?? '',
                tipoIdentificacion: f.cliente.tipoIdentificacion ?? '',
                numeroIdentificacion: f.cliente.numeroIdentificacion ?? '',
                idLista: f.cliente.idLista,
                idSucursalPrincipal: '',
              })
            }}
          >
            Editar
          </button>
          <button
            type="button"
            className="quiet-action"
            disabled={enviando}
            onClick={() => setConfirmacion({ cliente: f.cliente, activar: !f.cliente.activo })}
          >
            {f.cliente.activo ? 'Inactivar' : 'Reactivar'}
          </button>
        </div>
      ),
    })
  }

  const avisosVisibles = (pagina.datos?.elementos ?? []).flatMap((fila) =>
    avisosDeCliente(fila).map((aviso) => `${fila.cliente.razonSocial}: ${aviso}`),
  )

  return (
    <section>
      <header className="pagina-encabezado">
        <div>
          <p className="eyebrow">Comercial</p>
          <h2>Clientes</h2>
          <p className="ayuda">
            Un cliente comercial es el comercio que compra, no una cuenta de acceso. La sucursal
            principal queda habilitada al crearlo; las demás se agregan desde su ficha. La
            identificación fiscal se compara sin separadores, así que 20-1234-5 y 2012345 son la
            misma.
          </p>
        </div>
        {puedeAdministrar && (
          <button type="button" onClick={abrirAlta} disabled={enviando || listas.cargando}>
            Nuevo cliente
          </button>
        )}
      </header>

      <Mensaje error={error || pagina.error || listas.error} exito={mensaje} />

      {avisosVisibles.length > 0 && (
        <div className="formulario-panel">
          <h3>Avisos</h3>
          <ul className="ayuda">
            {avisosVisibles.map((aviso) => (
              <li key={aviso}>{aviso}</li>
            ))}
          </ul>
        </div>
      )}

      <form className="formulario-fila" onSubmit={(e) => e.preventDefault()}>
        <Campo etiqueta="Buscar" id="cl-texto">
          <input
            id="cl-texto"
            value={texto}
            onChange={(e) => {
              setTexto(e.target.value)
              setNumero(1)
            }}
            placeholder="Razón social, código, identificación o contacto"
          />
        </Campo>
        <Campo etiqueta="Estado" id="cl-estado">
          <select
            id="cl-estado"
            value={activo}
            onChange={(e) => {
              setActivo(e.target.value)
              setNumero(1)
            }}
          >
            <option value="">Todos</option>
            <option value="true">Activos</option>
            <option value="false">Inactivos</option>
          </select>
        </Campo>
      </form>

      {editando !== null && (
        <form className="formulario-panel" onSubmit={guardar}>
          <h3>{editando === 'nuevo' ? 'Nuevo cliente' : 'Editar cliente'}</h3>
          <div className="formulario-grilla">
            <Campo
              etiqueta="Código"
              id="cl-codigo"
              ayuda={editando === 'nuevo' ? 'Único en la instalación.' : 'No se puede cambiar.'}
            >
              <input
                id="cl-codigo"
                value={formulario.codigo}
                maxLength={50}
                disabled={editando !== 'nuevo'}
                onChange={(e) => setFormulario({ ...formulario, codigo: e.target.value })}
                required
              />
            </Campo>
            <Campo etiqueta="Razón social o nombre" id="cl-razon">
              <input
                id="cl-razon"
                value={formulario.razonSocial}
                maxLength={200}
                onChange={(e) => setFormulario({ ...formulario, razonSocial: e.target.value })}
                required
              />
            </Campo>
            <Campo etiqueta="Nombre comercial" id="cl-comercial">
              <input
                id="cl-comercial"
                value={formulario.nombreComercial}
                maxLength={200}
                onChange={(e) => setFormulario({ ...formulario, nombreComercial: e.target.value })}
              />
            </Campo>
            <Campo
              etiqueta="Tipo de identificación"
              id="cl-tipo"
              ayuda="Se informa junto con el número, o no se informa."
            >
              <input
                id="cl-tipo"
                value={formulario.tipoIdentificacion}
                maxLength={20}
                placeholder="CUIT, DNI, RUT"
                onChange={(e) => setFormulario({ ...formulario, tipoIdentificacion: e.target.value })}
              />
            </Campo>
            <Campo etiqueta="Número" id="cl-numero">
              <input
                id="cl-numero"
                value={formulario.numeroIdentificacion}
                maxLength={50}
                onChange={(e) => setFormulario({ ...formulario, numeroIdentificacion: e.target.value })}
              />
            </Campo>
            <Campo etiqueta="Lista de precios" id="cl-lista">
              <select
                id="cl-lista"
                value={formulario.idLista}
                onChange={(e) => setFormulario({ ...formulario, idLista: e.target.value })}
                required
              >
                <option value="">Elegir</option>
                {(listas.datos ?? []).map((lista) => (
                  <option key={lista.idLista} value={lista.idLista}>
                    {lista.nombre}
                    {lista.esPredeterminada ? ' (predeterminada)' : ''}
                  </option>
                ))}
              </select>
            </Campo>
            {editando === 'nuevo' && (
              <Campo
                etiqueta="Sucursal principal"
                id="cl-sucursal"
                ayuda="Queda habilitada de entrada. Las demás se agregan desde la ficha."
              >
                <select
                  id="cl-sucursal"
                  value={formulario.idSucursalPrincipal}
                  onChange={(e) =>
                    setFormulario({ ...formulario, idSucursalPrincipal: e.target.value })
                  }
                  required
                >
                  <option value="">Elegir</option>
                  {(sucursales.datos ?? []).map((sucursal) => (
                    <option key={sucursal.idSucursal} value={sucursal.idSucursal}>
                      {sucursal.codigo} · {sucursal.nombre}
                    </option>
                  ))}
                </select>
              </Campo>
            )}
          </div>
          <div className="acciones-formulario">
            <button type="submit" disabled={enviando}>Guardar</button>
            <button type="button" className="quiet-action" onClick={() => setEditando(null)}>
              Cancelar
            </button>
          </div>
        </form>
      )}

      {pagina.cargando ? (
        <Cargando />
      ) : (
        <>
          <Tabla
            columnas={columnas}
            filas={pagina.datos?.elementos ?? []}
            clave={(f) => f.cliente.idCliente}
            vacio="Todavía no hay clientes para ese filtro."
          />
          <Paginacion pagina={pagina.datos} onCambiar={setNumero} />
        </>
      )}

      <Confirmacion
        abierto={confirmacion !== null}
        titulo={confirmacion?.activar ? 'Reactivar cliente' : 'Inactivar cliente'}
        detalle={
          confirmacion?.activar
            ? 'Vuelve a poder originar pedidos. Si otro cliente tomó su identificación fiscal, la reactivación se rechaza.'
            : 'Deja de originar pedidos nuevos. Sus contactos, domicilios e historial siguen consultables.'
        }
        onConfirmar={resolverConfirmacion}
        onCancelar={() => setConfirmacion(null)}
      />
    </section>
  )
}
