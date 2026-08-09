import { useState } from 'react'
import { cumplePolitica, password, POLITICA_PASSWORD } from '../usuariosClient.js'
import { Campo, Mensaje } from '../components/Ui.jsx'

/**
 * Cambio de password propio.
 *
 * Con `obligatorio`, es lo único que el usuario puede hacer: el backend rechaza
 * cualquier otro endpoint hasta que lo complete, así que la pantalla no ofrece
 * salida más que cerrar sesión.
 */
export default function CambiarPassword({ obligatorio = false, onCambiado, onCerrarSesion }) {
  const [actual, setActual] = useState('')
  const [nuevo, setNuevo] = useState('')
  const [repetido, setRepetido] = useState('')
  const [error, setError] = useState('')
  const [mensaje, setMensaje] = useState('')
  const [enviando, setEnviando] = useState(false)

  async function guardar(evento) {
    evento.preventDefault()
    setError('')
    setMensaje('')

    if (nuevo !== repetido) {
      setError('Los dos passwords nuevos tienen que coincidir.')
      return
    }

    if (!cumplePolitica(nuevo)) {
      setError(POLITICA_PASSWORD)
      return
    }

    setEnviando(true)

    try {
      await password.cambiar(actual, nuevo)
      setActual('')
      setNuevo('')
      setRepetido('')
      setMensaje('Password actualizado. Las sesiones abiertas en otros dispositivos se cerraron.')
      await onCambiado?.()
    } catch (fallo) {
      setError(fallo.message)
    } finally {
      setEnviando(false)
    }
  }

  const contenido = (
    <>
      <Mensaje error={error} exito={mensaje} />

      <form className="formulario-panel" onSubmit={guardar}>
        <div className="formulario-grilla">
          <Campo etiqueta="Password actual" id="cp-actual">
            <input
              id="cp-actual"
              type="password"
              autoComplete="current-password"
              value={actual}
              onChange={(e) => setActual(e.target.value)}
              required
            />
          </Campo>
          <Campo etiqueta="Password nuevo" id="cp-nuevo" ayuda={POLITICA_PASSWORD}>
            <input
              id="cp-nuevo"
              type="password"
              autoComplete="new-password"
              value={nuevo}
              onChange={(e) => setNuevo(e.target.value)}
              required
            />
          </Campo>
          <Campo etiqueta="Repetir el nuevo" id="cp-repetido">
            <input
              id="cp-repetido"
              type="password"
              autoComplete="new-password"
              value={repetido}
              onChange={(e) => setRepetido(e.target.value)}
              required
            />
          </Campo>
        </div>
        <div className="acciones-formulario">
          <button type="submit" disabled={enviando}>Cambiar password</button>
          {obligatorio && (
            <button type="button" className="quiet-action" onClick={() => onCerrarSesion?.(false)}>
              Cerrar sesión
            </button>
          )}
        </div>
      </form>
    </>
  )

  if (!obligatorio) {
    return (
      <section>
        <header className="pagina-encabezado">
          <div>
            <p className="eyebrow">Tu cuenta</p>
            <h2>Cambiar password</h2>
            <p className="ayuda">
              Cambiarlo cierra las sesiones abiertas en otros dispositivos. Esta sigue abierta.
            </p>
          </div>
        </header>
        {contenido}
      </section>
    )
  }

  return (
    <main className="application-shell">
      <header className="application-header">
        <span className="product-mark">D</span>
        <div>
          <p className="eyebrow">Distribuidora</p>
          <h1>Cambio de password obligatorio</h1>
        </div>
      </header>

      <section className="sign-in" aria-labelledby="cambio-obligatorio">
        <div className="sign-in-copy">
          <p className="eyebrow">Credencial temporal</p>
          <h2 id="cambio-obligatorio">Elegí tu password</h2>
          <p>
            El password con el que entraste es temporal y de un solo uso. Hasta que lo cambies no
            podés usar el resto del sistema.
          </p>
        </div>
        <div>{contenido}</div>
      </section>
    </main>
  )
}
