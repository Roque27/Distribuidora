using Distribuidora.Backend.Inventario;
using Xunit;

namespace Distribuidora.Backend.Tests;

public sealed class IdempotenciaTests
{
    private sealed class RepositorioEnMemoria : IIdempotenciaRepository
    {
        private readonly Dictionary<(string, int), RegistroIdempotencia> registros = new();
        private readonly object candado = new();

        public int Reservas { get; private set; }

        public Task<bool> ReservarAsync(
            string clave,
            int idUsuario,
            string operacion,
            string hashCuerpo,
            CancellationToken cancellationToken = default)
        {
            lock (candado)
            {
                Reservas++;
                if (registros.ContainsKey((clave, idUsuario)))
                {
                    return Task.FromResult(false);
                }

                registros[(clave, idUsuario)] = new RegistroIdempotencia(
                    clave, idUsuario, operacion, hashCuerpo, null, null);
                return Task.FromResult(true);
            }
        }

        public Task<RegistroIdempotencia?> ObtenerAsync(
            string clave,
            int idUsuario,
            CancellationToken cancellationToken = default)
        {
            lock (candado)
            {
                return Task.FromResult(
                    registros.TryGetValue((clave, idUsuario), out var registro) ? registro : null);
            }
        }

        public Task CompletarAsync(
            string clave,
            int idUsuario,
            int estado,
            string respuesta,
            CancellationToken cancellationToken = default)
        {
            lock (candado)
            {
                var registro = registros[(clave, idUsuario)];
                registros[(clave, idUsuario)] = registro with { Estado = estado, Respuesta = respuesta };
                return Task.CompletedTask;
            }
        }

        public Task LiberarAsync(string clave, int idUsuario, CancellationToken cancellationToken = default)
        {
            lock (candado)
            {
                if (registros.TryGetValue((clave, idUsuario), out var registro) && registro.Estado is null)
                {
                    registros.Remove((clave, idUsuario));
                }

                return Task.CompletedTask;
            }
        }
    }

    [Fact]
    public async Task LaPrimeraEjecucionRealizaElTrabajo()
    {
        var repositorio = new RepositorioEnMemoria();
        var servicio = new IdempotenciaService(repositorio);
        var ejecuciones = 0;

        var resultado = await servicio.EjecutarAsync("k1", 1, "op", new { cantidad = 5 }, () =>
        {
            ejecuciones++;
            return Task.FromResult((201, "{\"id\":1}"));
        });

        Assert.Equal(EstadoIdempotencia.Ejecutada, resultado.Estado);
        Assert.Equal(201, resultado.EstadoHttp);
        Assert.Equal(1, ejecuciones);
    }

    [Fact]
    public async Task RepetirLaMismaClaveDevuelveLaRespuestaOriginalSinTrabajar()
    {
        var servicio = new IdempotenciaService(new RepositorioEnMemoria());
        var ejecuciones = 0;
        var cuerpo = new { cantidad = 5 };

        Task<(int, string)> Accion()
        {
            ejecuciones++;
            return Task.FromResult((201, $"{{\"ejecucion\":{ejecuciones}}}"));
        }

        await servicio.EjecutarAsync("k1", 1, "op", cuerpo, Accion);
        var segunda = await servicio.EjecutarAsync("k1", 1, "op", cuerpo, Accion);

        Assert.Equal(EstadoIdempotencia.Repetida, segunda.Estado);
        Assert.Equal(201, segunda.EstadoHttp);
        Assert.Equal("{\"ejecucion\":1}", segunda.Respuesta);
        Assert.Equal(1, ejecuciones);
    }

    [Fact]
    public async Task LaMismaClaveConCuerpoDistintoEsUnConflicto()
    {
        var servicio = new IdempotenciaService(new RepositorioEnMemoria());

        await servicio.EjecutarAsync("k1", 1, "op", new { cantidad = 5 }, () => Task.FromResult((201, "{}")));
        var segunda = await servicio.EjecutarAsync("k1", 1, "op", new { cantidad = 9 }, () => Task.FromResult((201, "{}")));

        Assert.Equal(EstadoIdempotencia.Conflicto, segunda.Estado);
    }

    [Fact]
    public async Task LaMismaClaveEnOtraOperacionEsUnConflicto()
    {
        var servicio = new IdempotenciaService(new RepositorioEnMemoria());
        var cuerpo = new { cantidad = 5 };

        await servicio.EjecutarAsync("k1", 1, "inventario.ingreso", cuerpo, () => Task.FromResult((201, "{}")));
        var segunda = await servicio.EjecutarAsync("k1", 1, "inventario.egreso", cuerpo, () => Task.FromResult((201, "{}")));

        Assert.Equal(EstadoIdempotencia.Conflicto, segunda.Estado);
    }

    [Fact]
    public async Task LaMismaClaveDeOtroUsuarioNoColisiona()
    {
        var servicio = new IdempotenciaService(new RepositorioEnMemoria());
        var cuerpo = new { cantidad = 5 };
        var ejecuciones = 0;

        Task<(int, string)> Accion()
        {
            ejecuciones++;
            return Task.FromResult((201, "{}"));
        }

        await servicio.EjecutarAsync("k1", 1, "op", cuerpo, Accion);
        var otra = await servicio.EjecutarAsync("k1", 2, "op", cuerpo, Accion);

        Assert.Equal(EstadoIdempotencia.Ejecutada, otra.Estado);
        Assert.Equal(2, ejecuciones);
    }

    /// <summary>
    /// Una operación que falla no puede quedar bloqueada por su propia clave: el
    /// trabajo nunca se realizó, así que un reintento legítimo debe poder
    /// ejecutarlo.
    /// </summary>
    [Fact]
    public async Task UnaAccionQueFallaLiberaLaClaveParaElReintento()
    {
        var servicio = new IdempotenciaService(new RepositorioEnMemoria());
        var cuerpo = new { cantidad = 5 };
        var intentos = 0;

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => servicio.EjecutarAsync("k1", 1, "op", cuerpo, () =>
            {
                intentos++;
                throw new InvalidOperationException("fallo transitorio");
            }));

        var reintento = await servicio.EjecutarAsync("k1", 1, "op", cuerpo, () =>
        {
            intentos++;
            return Task.FromResult((201, "{\"ok\":true}"));
        });

        Assert.Equal(EstadoIdempotencia.Ejecutada, reintento.Estado);
        Assert.Equal(2, intentos);
    }

    /// <summary>
    /// Dos peticiones simultáneas con la misma clave: una ejecuta y la otra
    /// recibe "en curso" o la respuesta ya guardada, pero el trabajo ocurre una
    /// sola vez.
    /// </summary>
    [Fact]
    public async Task DosEjecucionesSimultaneasRealizanElTrabajoUnaSolaVez()
    {
        var servicio = new IdempotenciaService(new RepositorioEnMemoria());
        var cuerpo = new { cantidad = 5 };
        var ejecuciones = 0;
        var comenzo = new TaskCompletionSource();
        var liberar = new TaskCompletionSource();

        async Task<(int, string)> Accion()
        {
            Interlocked.Increment(ref ejecuciones);
            comenzo.TrySetResult();
            await liberar.Task;
            return (201, "{\"ok\":true}");
        }

        var primera = servicio.EjecutarAsync("k1", 1, "op", cuerpo, Accion);
        await comenzo.Task;

        var segunda = await servicio.EjecutarAsync("k1", 1, "op", cuerpo, Accion);
        Assert.Equal(EstadoIdempotencia.EnCurso, segunda.Estado);

        liberar.SetResult();
        var resultadoPrimera = await primera;

        Assert.Equal(EstadoIdempotencia.Ejecutada, resultadoPrimera.Estado);
        Assert.Equal(1, ejecuciones);

        var tercera = await servicio.EjecutarAsync("k1", 1, "op", cuerpo, Accion);
        Assert.Equal(EstadoIdempotencia.Repetida, tercera.Estado);
        Assert.Equal(1, ejecuciones);
    }

    [Fact]
    public void ElHashDependeDelContenidoYNoDeLaInstancia()
    {
        Assert.Equal(
            IdempotenciaService.CalcularHash(new { cantidad = 5, motivo = "x" }),
            IdempotenciaService.CalcularHash(new { cantidad = 5, motivo = "x" }));

        Assert.NotEqual(
            IdempotenciaService.CalcularHash(new { cantidad = 5 }),
            IdempotenciaService.CalcularHash(new { cantidad = 6 }));
    }
}
