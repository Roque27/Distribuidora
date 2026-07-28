using System.ComponentModel.DataAnnotations;

namespace Distribuidora.Backend.Configuration;

public sealed class DatabaseOptions : IValidatableObject
{
    public const string SectionName = "ConnectionStrings";

    [Required]
    public string? DefaultConnection { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        var results = new List<ValidationResult>();

        if (string.IsNullOrWhiteSpace(DefaultConnection))
        {
            results.Add(new ValidationResult(
                "The required configuration key 'ConnectionStrings:DefaultConnection' is missing or empty.",
                new[] { nameof(DefaultConnection) }));
        }

        if (!string.IsNullOrWhiteSpace(DefaultConnection))
        {
            try
            {
                _ = new Npgsql.NpgsqlConnectionStringBuilder(DefaultConnection);
            }
            catch (ArgumentException)
            {
                results.Add(new ValidationResult(
                    "The configuration key 'ConnectionStrings:DefaultConnection' is not a valid PostgreSQL connection string.",
                    new[] { nameof(DefaultConnection) }));
            }
        }

        return results;
    }
}