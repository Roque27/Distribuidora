using Distribuidora.Backend.Identity;
using Microsoft.AspNetCore.Authorization;

namespace Distribuidora.Backend.Authorization;

public static class AuthorizationPolicies
{
    public const string AdministracionInterna = "AdministracionInterna";
    public const string ConsultaDirectiva = "ConsultaDirectiva";
    public const string OperacionComercial = "OperacionComercial";
    public const string OperacionReparto = "OperacionReparto";
    public const string PortalCliente = "PortalCliente";
    public const string PortalPreventista = "PortalPreventista";

    // Decisión D012. La política nombra la capacidad, no el rol: cuando exista
    // un rol de depósito o de compras se le asignan estas políticas sin tocar
    // ningún endpoint.
    public const string CatalogoAdministrar = "CatalogoAdministrar";
    public const string CatalogoConsultar = "CatalogoConsultar";
    public const string InventarioConsultar = "InventarioConsultar";
    public const string InventarioOperar = "InventarioOperar";
    public const string InventarioAjustar = "InventarioAjustar";
    public const string ComprasOperar = "ComprasOperar";
    public const string ComprasExcepcion = "ComprasExcepcion";
    public const string PreciosAdministrar = "PreciosAdministrar";
    public const string UsuariosAdministrar = "UsuariosAdministrar";
    public const string ClientesAdministrar = "ClientesAdministrar";
    public const string PedidosTomar = "PedidosTomar";
    public const string PedidosAprobar = "PedidosAprobar";

    public static void Configure(AuthorizationOptions options)
    {
        options.FallbackPolicy = new AuthorizationPolicyBuilder()
            .RequireAuthenticatedUser()
            .Build();

        options.AddPolicy(AdministracionInterna, policy => policy.RequireRole(
            RoleCodes.Administrador,
            RoleCodes.Administracion));

        options.AddPolicy(ConsultaDirectiva, policy => policy.RequireRole(
            RoleCodes.Administrador,
            RoleCodes.Directivo));

        options.AddPolicy(OperacionComercial, policy => policy.RequireRole(
            RoleCodes.Administrador,
            RoleCodes.Administracion,
            RoleCodes.Vendedor));

        options.AddPolicy(OperacionReparto, policy => policy.RequireRole(
            RoleCodes.Administrador,
            RoleCodes.Repartidor));

        options.AddPolicy(PortalCliente, policy => policy.RequireRole(RoleCodes.Cliente));

        // El acceso de ADMINISTRADOR a los portales no se presume, igual que en
        // US009: actuar como un preventista requeriria una funcion explicita de
        // impersonacion.
        options.AddPolicy(PortalPreventista, policy => policy.RequireRole(RoleCodes.Preventista));

        options.AddPolicy(CatalogoAdministrar, policy => policy.RequireRole(
            RoleCodes.Administrador,
            RoleCodes.Administracion));

        options.AddPolicy(CatalogoConsultar, policy => policy.RequireRole(
            RoleCodes.Administrador,
            RoleCodes.Directivo,
            RoleCodes.Administracion,
            RoleCodes.Vendedor));

        options.AddPolicy(InventarioConsultar, policy => policy.RequireRole(
            RoleCodes.Administrador,
            RoleCodes.Directivo,
            RoleCodes.Administracion));

        // Separadas de InventarioConsultar y entre si: hoy resuelven a los
        // mismos dos roles, pero un futuro rol de deposito recibe Operar sin
        // recibir Ajustar, que corrige saldos contra un conteo fisico.
        options.AddPolicy(InventarioOperar, policy => policy.RequireRole(
            RoleCodes.Administrador,
            RoleCodes.Administracion));

        options.AddPolicy(InventarioAjustar, policy => policy.RequireRole(
            RoleCodes.Administrador,
            RoleCodes.Administracion));

        options.AddPolicy(ComprasOperar, policy => policy.RequireRole(
            RoleCodes.Administrador,
            RoleCodes.Administracion));

        // Separada de ComprasOperar porque US013 exige autorizacion especifica
        // para la recepcion directa y para el costo real divergente: quien carga
        // una recepcion normal no necesariamente puede saltear la orden.
        options.AddPolicy(ComprasExcepcion, policy => policy.RequireRole(
            RoleCodes.Administrador,
            RoleCodes.Administracion));

        // Administrar precios es cargar y actualizar importes. Cotizar no pide
        // esta politica: la cotizacion la consulta quien vende, y por eso el
        // endpoint de cotizacion queda bajo OperacionComercial.
        options.AddPolicy(PreciosAdministrar, policy => policy.RequireRole(
            RoleCodes.Administrador,
            RoleCodes.Administracion));

        // La politica abre el padron de usuarios a ADMINISTRACION. Lo que esa
        // politica no distingue —quien puede tocar la cuenta de un
        // ADMINISTRADOR— lo resuelve el servicio, porque depende del rol del
        // usuario objetivo y no solo del rol de quien llama.
        options.AddPolicy(UsuariosAdministrar, policy => policy.RequireRole(
            RoleCodes.Administrador,
            RoleCodes.Administracion));

        options.AddPolicy(ClientesAdministrar, policy => policy.RequireRole(
            RoleCodes.Administrador,
            RoleCodes.Administracion));

        // El vendedor entra por esta politica y queda limitado a su cartera
        // dentro del servicio: la restriccion sigue al rol y no a la pantalla.
        // El cliente y el preventista toman pedidos desde el portal, con sus
        // propias politicas.
        // El preventista toma pedidos por su cartera, igual que el vendedor de
        // calle: la diferencia entre los dos es desde dónde trabajan, no qué
        // pueden hacer. Sin este rol acá, la restricción por cartera que ya
        // distingue al preventista dentro del servicio de pedidos no se alcanza
        // nunca, porque ninguna ruta lo deja entrar.
        options.AddPolicy(PedidosTomar, policy => policy.RequireRole(
            RoleCodes.Administrador,
            RoleCodes.Administracion,
            RoleCodes.Vendedor,
            RoleCodes.Preventista));

        // Aprobar compromete mercaderia real: reserva stock y se lo quita a
        // cualquier otro pedido. La historia lo restringe a administracion, y por
        // eso el vendedor y el preventista quedan afuera aunque tomen el pedido.
        options.AddPolicy(PedidosAprobar, policy => policy.RequireRole(
            RoleCodes.Administrador,
            RoleCodes.Administracion));
    }
}