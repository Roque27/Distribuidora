using System.ComponentModel.DataAnnotations;

namespace Distribuidora.Backend.Configuration;

/// <summary>
/// Trabajos programados de D010. El almacenamiento es el mismo PostgreSQL del
/// negocio pero en un esquema aparte que administra Hangfire: el migrador de
/// US007 gobierna el esquema de negocio y nada más.
/// </summary>
public sealed class TrabajosOptions : IValidatableObject
{
    public const string SectionName = "Trabajos";

    /// <summary>
    /// Apaga el servidor de trabajos sin desarmar el registro. Un ambiente que
    /// corre varias instancias del backend puede querer que solo una procese la
    /// cola, y una máquina de desarrollo puede no querer procesarla nunca.
    /// </summary>
    public bool Habilitados { get; set; } = true;

    /// <summary>
    /// Esquema propio de Hangfire. Fuera del migrador, según D010.
    /// </summary>
    public string EsquemaHangfire { get; set; } = "hangfire";

    /// <summary>
    /// Horario por decisión de D010: con un barrido diario el vencimiento real
    /// caería entre 24 y 48 horas según la hora en que se emitió la propuesta, y
    /// el stock quedaría reservado todo ese lapso.
    /// </summary>
    public string VencimientoPropuestasCron { get; set; } = "0 * * * *";

    /// <summary>
    /// El tablero de Hangfire no se expone salvo que alguien lo pida, y cuando
    /// se expone exige la política de administración interna.
    /// </summary>
    public bool DashboardHabilitado { get; set; }

    public string DashboardRuta { get; set; } = "/hangfire";

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (string.IsNullOrWhiteSpace(EsquemaHangfire))
        {
            yield return new ValidationResult(
                "The configuration key 'Trabajos:EsquemaHangfire' must not be empty.",
                new[] { nameof(EsquemaHangfire) });
        }

        var campos = VencimientoPropuestasCron?.Split(
            ' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (campos is not { Length: 5 or 6 })
        {
            yield return new ValidationResult(
                "The configuration key 'Trabajos:VencimientoPropuestasCron' must be a cron expression of five or six fields.",
                new[] { nameof(VencimientoPropuestasCron) });
        }

        if (DashboardHabilitado && !DashboardRuta.StartsWith('/'))
        {
            yield return new ValidationResult(
                "The configuration key 'Trabajos:DashboardRuta' must start with '/'.",
                new[] { nameof(DashboardRuta) });
        }
    }
}
