using Distribuidora.Backend.Catalogo;
using Distribuidora.Backend.Precios;

namespace Distribuidora.Backend.Pedidos;

/// <summary>
/// Qué le puede comprar un cliente a una sucursal, ya cotizado.
///
/// **La lista de precios sale del cliente y nunca del pedido del que llama.** Un
/// parámetro de lista en la consulta sería una forma de pedir el catálogo de otro
/// comercio, y el portal ni siquiera manda el identificador del cliente: sale del
/// vínculo de la sesión.
///
/// El alcance lo resuelve <see cref="PedidoService.ValidarContextoAsync"/>, el
/// mismo que autoriza la toma del pedido. Ver el catálogo de un cliente y poder
/// pedirle son la misma pregunta, y contestarla en dos lugares es garantizar que
/// algún día discrepen.
/// </summary>
public sealed class CatalogoVentaService
{
    private readonly ICatalogoVentaRepository catalogo;
    private readonly IListaPreciosRepository listas;
    private readonly PedidoService pedidos;

    public CatalogoVentaService(
        ICatalogoVentaRepository catalogo,
        IListaPreciosRepository listas,
        PedidoService pedidos)
    {
        this.catalogo = catalogo;
        this.listas = listas;
        this.pedidos = pedidos;
    }

    public async Task<Resultado<PaginaCatalogo>> ConsultarAsync(
        FiltroCatalogo filtro,
        TomadorDePedido tomador,
        DateTimeOffset? fecha = null,
        CancellationToken cancellationToken = default)
    {
        var contexto = await pedidos.ValidarContextoAsync(
            filtro.IdCliente, filtro.IdSucursal, tomador, cancellationToken);
        if (!contexto.EsExito)
        {
            return Resultado<PaginaCatalogo>.Error(contexto.Codigo!, contexto.Mensaje!);
        }

        var lista = await listas.ObtenerAsync(contexto.Valor!.IdLista, cancellationToken);
        if (lista is null || !lista.Activo)
        {
            // El cliente apunta a una lista que se dio de baja. No se cae a la
            // predeterminada: cotizarle con otra lista sin avisar le cambiaría los
            // precios en silencio, que es peor que un catálogo vacío.
            return Resultado<PaginaCatalogo>.Error(
                ErroresPedidos.DatosInvalidos,
                "La lista de precios del cliente está inactiva o no existe.");
        }

        return Resultado<PaginaCatalogo>.Exito(await catalogo.ConsultarAsync(
            lista.IdLista,
            filtro,
            fecha ?? DateTimeOffset.UtcNow,
            cancellationToken));
    }
}
