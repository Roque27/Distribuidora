import { useState } from 'react'
import { organizacion } from '../inventarioClient.js'
import { Campo, Cargando, Confirmacion, Mensaje, Tabla } from '../components/Ui.jsx'
import { useRecurso } from '../hooks/useRecurso.js'
import { useSesion } from '../sesion.js'

const EMPRESA_VACIA = {
  razonSocial: '',
  identificacionFiscal: '',
  domicilio: '',
  moneda: 'ARS',
  zonaHoraria: 'America/Argentina/Buenos_Aires',
}

export default function Organizacion() {
  const { puedeAdministrar } = useSesion()
  const empresa = useRecurso(() => organizacion.empresa().catch(() => null))
  const sucursales = useRecurso(() => organizacion.sucursales())
  const depositos = useRecurso(() => organizacion.depositos())

  const [formEmpresa, setFormEmpresa] = useState(null)
  const [nuevaSucursal, setNuevaSucursal] = useState({ codigo: '', nombre: '' })
  const [nuevoDeposito, setNuevoDeposito] = useState({ idSucursal: '', codigo: '', nombre: '' })
  const [mensaje, setMensaje] = useState('')
  const [error, setError] = useState('')
  const [enviando, setEnviando] = useState(false)
  const [confirmacion, setConfirmacion] = useState(null)

  async function ejecutar(accion, exito, alTerminar) {
    setEnviando(true)
    setError('')
    setMensaje('')

    try {
      await accion()
      setMensaje(exito)
      alTerminar?.()
    } catch (fallo) {
      setError(fallo.message)
    } finally {
      setEnviando(false)
    }
  }

  const nombrePorSucursal = new Map((sucursales.datos ?? []).map((s) => [s.idSucursal, s.nombre]))

  const columnasDepositos = [
    { clave: 'nombre', titulo: 'Depósito', render: (f) => f.nombre },
    { clave: 'codigo', titulo: 'Código', render: (f) => <code>{f.codigo}</code> },
    {
      clave: 'sucursal',
      titulo: 'Sucursal',
      render: (f) => nombrePorSucursal.get(f.idSucursal) ?? '—',
    },
    {
      clave: 'estado',
      titulo: 'Estado',
      render: (f) => (
        <span className={f.activo ? 'etiqueta etiqueta-activo' : 'etiqueta'}>
          {f.activo ? 'activo' : 'inactivo'}
        </span>
      ),
    },
  ]

  if (puedeAdministrar) {
    columnasDepositos.push({
      clave: 'acciones',
      titulo: 'Acciones',
      render: (f) => (
        <button type="button" className="quiet-action" onClick={() => setConfirmacion(f)}>
          {f.activo ? 'Inactivar' : 'Activar'}
        </button>
      ),
    })
  }

  return (
    <section>
      <header className="pagina-encabezado">
        <div>
          <p className="eyebrow">Organización</p>
          <h2>Empresa, sucursales y depósitos</h2>
          <p className="ayuda">
            La instalación administra una sola empresa. Cada depósito pertenece a una sucursal, y las
            transferencias solo ocurren entre depósitos de la misma.
          </p>
        </div>
      </header>

      <Mensaje error={error || sucursales.error || depositos.error} exito={mensaje} />

      <h3>Empresa</h3>
      {empresa.cargando ? (
        <Cargando />
      ) : formEmpresa ? (
        <form
          className="formulario-panel"
          onSubmit={(e) => {
            e.preventDefault()
            ejecutar(
              () => organizacion.guardarEmpresa(formEmpresa),
              'Empresa guardada.',
              () => {
                setFormEmpresa(null)
                empresa.recargar()
              },
            )
          }}
        >
          <div className="formulario-grilla">
            <Campo etiqueta="Razón social" id="emp-razon">
              <input id="emp-razon" value={formEmpresa.razonSocial} onChange={(e) => setFormEmpresa({ ...formEmpresa, razonSocial: e.target.value })} maxLength={200} required />
            </Campo>
            <Campo etiqueta="Identificación fiscal" id="emp-id">
              <input id="emp-id" value={formEmpresa.identificacionFiscal ?? ''} onChange={(e) => setFormEmpresa({ ...formEmpresa, identificacionFiscal: e.target.value })} maxLength={50} />
            </Campo>
            <Campo etiqueta="Domicilio" id="emp-domicilio">
              <input id="emp-domicilio" value={formEmpresa.domicilio ?? ''} onChange={(e) => setFormEmpresa({ ...formEmpresa, domicilio: e.target.value })} maxLength={300} />
            </Campo>
            <Campo etiqueta="Moneda" id="emp-moneda" ayuda="Código de tres letras. Toda la instalación usa una sola.">
              <input id="emp-moneda" value={formEmpresa.moneda} onChange={(e) => setFormEmpresa({ ...formEmpresa, moneda: e.target.value.toUpperCase() })} maxLength={3} minLength={3} required />
            </Campo>
            <Campo etiqueta="Zona horaria" id="emp-zona">
              <input id="emp-zona" value={formEmpresa.zonaHoraria} onChange={(e) => setFormEmpresa({ ...formEmpresa, zonaHoraria: e.target.value })} maxLength={60} required />
            </Campo>
          </div>
          <div className="acciones-formulario">
            <button type="submit" disabled={enviando}>Guardar</button>
            <button type="button" className="quiet-action" onClick={() => setFormEmpresa(null)}>Cancelar</button>
          </div>
        </form>
      ) : (
        <div className="formulario-panel">
          {empresa.datos ? (
            <dl className="user-details">
              <div><dt>Razón social</dt><dd>{empresa.datos.razonSocial}</dd></div>
              <div><dt>Moneda</dt><dd>{empresa.datos.moneda}</dd></div>
              <div><dt>Zona horaria</dt><dd>{empresa.datos.zonaHoraria}</dd></div>
            </dl>
          ) : (
            <p className="ayuda">La empresa todavía no está configurada.</p>
          )}
          {puedeAdministrar && (
            <div className="acciones-formulario">
              <button type="button" onClick={() => setFormEmpresa(empresa.datos ?? EMPRESA_VACIA)}>
                {empresa.datos ? 'Editar' : 'Configurar'}
              </button>
            </div>
          )}
        </div>
      )}

      <h3>Sucursales</h3>
      {puedeAdministrar && (
        <form
          className="formulario-fila"
          onSubmit={(e) => {
            e.preventDefault()
            ejecutar(
              () => organizacion.crearSucursal(nuevaSucursal),
              'Sucursal creada.',
              () => {
                setNuevaSucursal({ codigo: '', nombre: '' })
                sucursales.recargar()
              },
            )
          }}
        >
          <Campo etiqueta="Código" id="suc-codigo">
            <input id="suc-codigo" value={nuevaSucursal.codigo} onChange={(e) => setNuevaSucursal({ ...nuevaSucursal, codigo: e.target.value })} maxLength={50} required />
          </Campo>
          <Campo etiqueta="Nombre" id="suc-nombre">
            <input id="suc-nombre" value={nuevaSucursal.nombre} onChange={(e) => setNuevaSucursal({ ...nuevaSucursal, nombre: e.target.value })} maxLength={150} required />
          </Campo>
          <div className="acciones-formulario">
            <button type="submit" disabled={enviando}>Crear</button>
          </div>
        </form>
      )}

      {sucursales.cargando ? (
        <Cargando />
      ) : (
        <Tabla
          columnas={[
            { clave: 'nombre', titulo: 'Sucursal', render: (f) => f.nombre },
            { clave: 'codigo', titulo: 'Código', render: (f) => <code>{f.codigo}</code> },
            {
              clave: 'estado',
              titulo: 'Estado',
              render: (f) => (
                <span className={f.activo ? 'etiqueta etiqueta-activo' : 'etiqueta'}>
                  {f.activo ? 'activa' : 'inactiva'}
                </span>
              ),
            },
          ]}
          filas={sucursales.datos ?? []}
          clave={(f) => f.idSucursal}
        />
      )}

      <h3>Depósitos</h3>
      {puedeAdministrar && (
        <form
          className="formulario-fila"
          onSubmit={(e) => {
            e.preventDefault()
            ejecutar(
              () => organizacion.crearDeposito({ ...nuevoDeposito, idSucursal: Number(nuevoDeposito.idSucursal) }),
              'Depósito creado.',
              () => {
                setNuevoDeposito({ idSucursal: '', codigo: '', nombre: '' })
                depositos.recargar()
              },
            )
          }}
        >
          <Campo etiqueta="Sucursal" id="dep-sucursal">
            <select id="dep-sucursal" value={nuevoDeposito.idSucursal} onChange={(e) => setNuevoDeposito({ ...nuevoDeposito, idSucursal: e.target.value })} required>
              <option value="">Elegir</option>
              {(sucursales.datos ?? []).filter((s) => s.activo).map((s) => (
                <option key={s.idSucursal} value={s.idSucursal}>{s.nombre}</option>
              ))}
            </select>
          </Campo>
          <Campo etiqueta="Código" id="dep-codigo">
            <input id="dep-codigo" value={nuevoDeposito.codigo} onChange={(e) => setNuevoDeposito({ ...nuevoDeposito, codigo: e.target.value })} maxLength={50} required />
          </Campo>
          <Campo etiqueta="Nombre" id="dep-nombre">
            <input id="dep-nombre" value={nuevoDeposito.nombre} onChange={(e) => setNuevoDeposito({ ...nuevoDeposito, nombre: e.target.value })} maxLength={150} required />
          </Campo>
          <div className="acciones-formulario">
            <button type="submit" disabled={enviando}>Crear</button>
          </div>
        </form>
      )}

      {depositos.cargando ? (
        <Cargando />
      ) : (
        <Tabla columnas={columnasDepositos} filas={depositos.datos ?? []} clave={(f) => f.idDeposito} />
      )}

      <Confirmacion
        abierto={confirmacion !== null}
        titulo={confirmacion?.activo ? 'Inactivar depósito' : 'Activar depósito'}
        detalle={
          confirmacion?.activo
            ? 'No admitirá movimientos nuevos. Sus existencias y su historial quedan consultables.'
            : 'Volverá a admitir movimientos.'
        }
        onConfirmar={() => {
          const actual = confirmacion
          setConfirmacion(null)
          ejecutar(
            () =>
              actual.activo
                ? organizacion.inactivarDeposito(actual.idDeposito)
                : organizacion.activarDeposito(actual.idDeposito),
            actual.activo ? 'Depósito inactivado.' : 'Depósito activado.',
            () => depositos.recargar(),
          )
        }}
        onCancelar={() => setConfirmacion(null)}
      />
    </section>
  )
}
