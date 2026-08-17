using Distribuidora.Backend.Logistica;

namespace Distribuidora.Backend.Trabajos;

/// <summary>
/// Barrido horario de propuestas vencidas (D010).
///
/// El trabajo no decide nada: la condición de vencimiento vive dentro de las
/// sentencias de <see cref="IPropuestaRepository.VencerAsync"/>, así que dos
/// ejecuciones superpuestas no cierran la misma propuesta dos veces. Esto es
/// solo el disparador.
///
/// No es la única defensa. Aceptar una propuesta comprueba el vencimiento por
/// su cuenta: una propuesta con más de 24 horas no se acepta aunque el barrido
/// todavía no haya pasado.
/// </summary>
public sealed class VencimientoPropuestasJob
{
    public const string Identificador = "propuestas-vencimiento";

    private readonly IPropuestaRepository propuestas;
    private readonly ILogger<VencimientoPropuestasJob> logger;

    public VencimientoPropuestasJob(
        IPropuestaRepository propuestas,
        ILogger<VencimientoPropuestasJob> logger)
    {
        this.propuestas = propuestas;
        this.logger = logger;
    }

    public async Task EjecutarAsync(CancellationToken cancellationToken = default)
    {
        var vencidas = await propuestas.VencerAsync(cancellationToken);

        // El barrido normal no encuentra nada: la mayoría de las horas no hay
        // ninguna propuesta cumpliendo las 24. Registrarlo igual llenaría el log
        // de líneas que no dicen nada.
        if (vencidas > 0)
        {
            logger.LogInformation(
                "Se vencieron {PropuestasVencidas} propuestas y se liberaron sus reservas temporales.",
                vencidas);
        }
    }
}
