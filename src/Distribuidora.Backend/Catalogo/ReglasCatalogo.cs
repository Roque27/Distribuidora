namespace Distribuidora.Backend.Catalogo;

/// <summary>
/// Reglas que cruzan varias tablas y por eso no pueden expresarse como `CHECK`
/// en V008. Son funciones puras para poder probarlas sin base de datos.
/// </summary>
public static class ReglasProducto
{
    public static Resultado ValidarConfiguracion(Producto producto, UnidadMedida unidadBase)
    {
        if (!TiposFisicos.EsConocido(producto.TipoFisico))
        {
            return Resultado.Error(
                ErroresCatalogo.DatosInvalidos,
                "El tipo físico del producto no es válido.");
        }

        if (!unidadBase.Activo)
        {
            return Resultado.Error(
                ErroresCatalogo.ReferenciaInactiva,
                "La unidad base indicada está inactiva.");
        }

        var tipoUnidad = unidadBase.CodigoTipoMedicion;

        if (producto.TipoFisico == TiposFisicos.UnitarioEmpaquetado
            && tipoUnidad != TiposMedicion.Cantidad)
        {
            return Resultado.Error(
                ErroresCatalogo.DimensionIncompatible,
                "Un producto unitario empaquetado necesita una unidad base de cantidad.");
        }

        if (producto.TipoFisico == TiposFisicos.Granel
            && tipoUnidad is not (TiposMedicion.Masa or TiposMedicion.Volumen))
        {
            return Resultado.Error(
                ErroresCatalogo.DimensionIncompatible,
                "Un producto a granel necesita una unidad base de masa o volumen.");
        }

        if (!producto.VentaGranel)
        {
            return producto.CantidadMinimaVenta is null && producto.IncrementoVenta is null
                ? Resultado.Exito()
                : Resultado.Error(
                    ErroresCatalogo.ConfiguracionIncompleta,
                    "El mínimo y el incremento solo aplican a un producto con venta a granel.");
        }

        if (producto.TipoFisico != TiposFisicos.Granel)
        {
            return Resultado.Error(
                ErroresCatalogo.ConfiguracionIncompleta,
                "La venta a granel solo puede habilitarse en un producto de tipo granel.");
        }

        if (producto.CantidadMinimaVenta is not { } minimo
            || producto.IncrementoVenta is not { } incremento
            || minimo <= 0
            || incremento <= 0)
        {
            return Resultado.Error(
                ErroresCatalogo.ConfiguracionIncompleta,
                "La venta a granel exige una cantidad mínima y un incremento positivos.");
        }

        if (!Cantidades.RespetaPrecision(minimo, unidadBase.Decimales)
            || !Cantidades.RespetaPrecision(incremento, unidadBase.Decimales))
        {
            return Resultado.Error(
                ErroresCatalogo.PrecisionInvalida,
                $"El mínimo y el incremento admiten hasta {unidadBase.Decimales} decimales en la unidad base.");
        }

        return Resultado.Exito();
    }

    public static Resultado ValidarActivacion(
        Producto producto,
        UnidadMedida unidadBase,
        IReadOnlyList<Presentacion> presentaciones)
    {
        if (producto.Estado == EstadosProducto.Inactivo)
        {
            return Resultado.Error(
                ErroresCatalogo.TransicionInvalida,
                "Un producto inactivo no vuelve a borrador ni se reactiva por esta operación.");
        }

        var configuracion = ValidarConfiguracion(producto, unidadBase);
        if (!configuracion.EsExito)
        {
            return configuracion;
        }

        if (!producto.Comprable && !producto.Vendible && !producto.Elaborable)
        {
            return Resultado.Error(
                ErroresCatalogo.ConfiguracionIncompleta,
                "El producto necesita al menos una capacidad operativa para activarse.");
        }

        if (producto.Comprable
            && !presentaciones.Any(p => p.Activo && p.HabilitadaCompra))
        {
            return Resultado.Error(
                ErroresCatalogo.ConfiguracionIncompleta,
                "Un producto comprable necesita al menos una presentación de compra activa.");
        }

        if (producto.Vendible
            && !producto.VentaGranel
            && !presentaciones.Any(p => p.Activo && p.HabilitadaVenta))
        {
            return Resultado.Error(
                ErroresCatalogo.ConfiguracionIncompleta,
                "Un producto vendible necesita una presentación de venta o una modalidad de granel válida.");
        }

        return Resultado.Exito();
    }
}

public static class ReglasPresentacion
{
    public static Resultado<decimal> ValidarYCalcularFactor(
        Producto producto,
        PresentacionRequest request,
        UnidadMedida unidadBase,
        UnidadMedida unidadContenida)
    {
        if (producto.Estado == EstadosProducto.Inactivo)
        {
            return Resultado<decimal>.Error(
                ErroresCatalogo.TransicionInvalida,
                "Un producto inactivo no admite presentaciones nuevas.");
        }

        if (!unidadContenida.Activo)
        {
            return Resultado<decimal>.Error(
                ErroresCatalogo.ReferenciaInactiva,
                "La unidad de la presentación está inactiva.");
        }

        if (unidadContenida.IdTipoMedicion != unidadBase.IdTipoMedicion)
        {
            return Resultado<decimal>.Error(
                ErroresCatalogo.DimensionIncompatible,
                "La unidad de la presentación pertenece a otro tipo de medición que la unidad base.");
        }

        var factor = Cantidades.CalcularFactorBase(request.CantidadContenida, unidadContenida, unidadBase);
        if (factor is null)
        {
            return Resultado<decimal>.Error(
                ErroresCatalogo.PrecisionInvalida,
                "La cantidad contenida no produce un factor válido hacia la unidad base.");
        }

        if (request.EsBase && factor.Value != 1m)
        {
            return Resultado<decimal>.Error(
                ErroresCatalogo.ConfiguracionIncompleta,
                "La presentación base debe equivaler exactamente a una unidad base.");
        }

        var nivel = string.IsNullOrWhiteSpace(request.Nivel) ? null : request.Nivel.Trim().ToUpperInvariant();

        if (producto.TipoFisico == TiposFisicos.UnitarioEmpaquetado)
        {
            if (nivel is null || !NivelesPresentacion.EsConocido(nivel))
            {
                return Resultado<decimal>.Error(
                    ErroresCatalogo.ConfiguracionIncompleta,
                    "Un producto unitario empaquetado exige un nivel de caja, blíster o unidad.");
            }
        }
        else if (nivel is not null)
        {
            return Resultado<decimal>.Error(
                ErroresCatalogo.ConfiguracionIncompleta,
                "El nivel de empaque solo aplica a productos unitarios empaquetados.");
        }

        if (request.ContenedorReposicion && producto.TipoFisico != TiposFisicos.Granel)
        {
            return Resultado<decimal>.Error(
                ErroresCatalogo.ConfiguracionIncompleta,
                "Los contenedores de reposición solo aplican a productos a granel.");
        }

        if (request.PermiteApertura && !request.ControlaCerrada)
        {
            return Resultado<decimal>.Error(
                ErroresCatalogo.ConfiguracionIncompleta,
                "Solo puede abrirse una presentación que se controla cerrada.");
        }

        return Resultado<decimal>.Exito(factor.Value);
    }

    /// <summary>
    /// La composición debe conciliar con los factores: abrir el padre tiene que
    /// entregar exactamente la misma cantidad base que ya declaraba.
    /// </summary>
    public static Resultado ValidarComposicion(
        Producto producto,
        Presentacion padre,
        Presentacion hija,
        decimal cantidad)
    {
        if (producto.TipoFisico != TiposFisicos.UnitarioEmpaquetado)
        {
            return Resultado.Error(
                ErroresCatalogo.ComposicionInvalida,
                "Solo un producto unitario empaquetado declara composición física.");
        }

        if (padre.IdProducto != producto.IdProducto || hija.IdProducto != producto.IdProducto)
        {
            return Resultado.Error(
                ErroresCatalogo.ComposicionInvalida,
                "Una composición no puede mezclar presentaciones de productos distintos.");
        }

        if (padre.IdPresentacion == hija.IdPresentacion)
        {
            return Resultado.Error(
                ErroresCatalogo.ComposicionInvalida,
                "Una presentación no puede componerse de sí misma.");
        }

        if (padre.Nivel is null
            || hija.Nivel is null
            || !NivelesPresentacion.PuedeContener(padre.Nivel, hija.Nivel))
        {
            return Resultado.Error(
                ErroresCatalogo.ComposicionInvalida,
                "La jerarquía admite caja sobre blíster o unidad, y blíster sobre unidad.");
        }

        if (cantidad <= 0 || decimal.Truncate(cantidad) != cantidad)
        {
            return Resultado.Error(
                ErroresCatalogo.ComposicionInvalida,
                "La cantidad contenida en la composición debe ser entera y positiva.");
        }

        if (hija.FactorBase * cantidad != padre.FactorBase)
        {
            return Resultado.Error(
                ErroresCatalogo.ComposicionInvalida,
                "La composición no concilia con el factor declarado por la presentación padre.");
        }

        return Resultado.Exito();
    }
}
