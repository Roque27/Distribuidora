using Microsoft.AspNetCore.Authorization;
using Microsoft.OpenApi.Models;
using Distribuidora.Backend.Authorization;
using Distribuidora.Backend.Extensions;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.

builder.Services.AddControllers();
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi(options =>
{
    options.AddDocumentTransformer((document, _, _) =>
    {
        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes["Bearer"] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
            Description = "JWT access token issued by the authentication endpoint."
        };

        return Task.CompletedTask;
    });
    options.AddOperationTransformer((operation, context, _) =>
    {
        var endpointMetadata = context.Description.ActionDescriptor.EndpointMetadata;
        if (endpointMetadata?.OfType<IAllowAnonymous>().Any() != true)
        {
            operation.Security ??= new List<OpenApiSecurityRequirement>();
            operation.Security.Add(new OpenApiSecurityRequirement
            {
                [new OpenApiSecurityScheme
                {
                    Reference = new OpenApiReference
                    {
                        Type = ReferenceType.SecurityScheme,
                        Id = "Bearer"
                    }
                }] = Array.Empty<string>()
            });
        }

        return Task.CompletedTask;
    });
});
builder.Services.AddDistribuidoraInfrastructure(builder.Configuration);
builder.Services.AddDistribuidoraIdentity(builder.Configuration);
builder.Services.AddDistribuidoraCatalogo();
builder.Services.AddDistribuidoraInventario();
builder.Services.AddDistribuidoraCompras();
builder.Services.AddDistribuidoraPrecios();
builder.Services.AddDistribuidoraClientes();
builder.Services.AddDistribuidoraPedidos();
builder.Services.AddDistribuidoraLogistica();
builder.Services.AddDistribuidoraProduccion();
builder.Services.AddDistribuidoraTrabajos(builder.Configuration);

var app = builder.Build();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();
}

app.UseHttpsRedirection();

app.UseCors(CorsPolicyNames.ClientApplications);
app.UseAuthentication();
app.UseAuthorization();

// Después de la autorización: primero se resuelve si el usuario puede estar acá,
// y recién entonces si su credencial se lo permite. Al revés, un anónimo pidiendo
// un endpoint protegido recibiría el aviso de cambio de password en lugar de 401.
app.UseMiddleware<CredencialPendienteMiddleware>();

// Después de la autorización: el tablero de trabajos, si el ambiente lo expone,
// se apoya en la política de administración interna.
app.UseDistribuidoraTrabajos();

app.MapControllers();
app.MapHealthChecks("/health/live", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions
{
    Predicate = registration => registration.Tags.Contains("live")
}).AllowAnonymous();
app.MapHealthChecks("/health/ready", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions
{
    Predicate = registration => registration.Tags.Contains("ready")
}).AllowAnonymous();

app.Run();

public partial class Program;
