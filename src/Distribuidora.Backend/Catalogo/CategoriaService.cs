namespace Distribuidora.Backend.Catalogo;

public sealed class CategoriaService
{
    private readonly ICategoriaRepository repository;

    public CategoriaService(ICategoriaRepository repository)
    {
        this.repository = repository;
    }

    public Task<IReadOnlyList<Categoria>> ListarAsync(
        bool soloActivas,
        CancellationToken cancellationToken = default)
    {
        return repository.ListarAsync(soloActivas, cancellationToken);
    }

    public Task<Categoria?> ObtenerAsync(int idCategoria, CancellationToken cancellationToken = default)
    {
        return repository.ObtenerAsync(idCategoria, cancellationToken);
    }

    public async Task<Resultado<Categoria>> CrearAsync(
        CategoriaRequest request,
        CancellationToken cancellationToken = default)
    {
        var codigo = Normalizacion.Codigo(request.Codigo!);
        var nombre = Normalizacion.Texto(request.Nombre!);
        if (codigo.Length == 0 || nombre.Length == 0)
        {
            return Resultado<Categoria>.Error(
                ErroresCatalogo.DatosInvalidos,
                "El código y el nombre no pueden quedar vacíos tras normalizarlos.");
        }

        if (request.IdCategoriaPadre is { } idPadre)
        {
            var padre = await repository.ObtenerAsync(idPadre, cancellationToken);
            if (padre is null)
            {
                return Resultado<Categoria>.Error(
                    ErroresCatalogo.ReferenciaInvalida,
                    "La categoría superior indicada no existe.");
            }

            if (!padre.Activo)
            {
                return Resultado<Categoria>.Error(
                    ErroresCatalogo.ReferenciaInactiva,
                    "La categoría superior indicada está inactiva.");
            }
        }

        var id = await repository.CrearAsync(codigo, nombre, request.IdCategoriaPadre, cancellationToken);
        if (id is null)
        {
            return Resultado<Categoria>.Error(
                ErroresCatalogo.CodigoDuplicado,
                "Ya existe una categoría con ese código.");
        }

        var creada = await repository.ObtenerAsync(id.Value, cancellationToken);
        return Resultado<Categoria>.Exito(creada!);
    }

    public async Task<Resultado<Categoria>> ActualizarAsync(
        int idCategoria,
        CategoriaRequest request,
        CancellationToken cancellationToken = default)
    {
        var codigo = Normalizacion.Codigo(request.Codigo!);
        var nombre = Normalizacion.Texto(request.Nombre!);
        if (codigo.Length == 0 || nombre.Length == 0)
        {
            return Resultado<Categoria>.Error(
                ErroresCatalogo.DatosInvalidos,
                "El código y el nombre no pueden quedar vacíos tras normalizarlos.");
        }

        var resultado = await repository.ActualizarAsync(
            idCategoria,
            codigo,
            nombre,
            request.IdCategoriaPadre,
            cancellationToken);

        return resultado switch
        {
            ActualizacionCategoria.Actualizada =>
                Resultado<Categoria>.Exito((await repository.ObtenerAsync(idCategoria, cancellationToken))!),
            ActualizacionCategoria.NoEncontrada =>
                Resultado<Categoria>.Error(ErroresCatalogo.NoEncontrado, "La categoría no existe."),
            ActualizacionCategoria.CodigoDuplicado =>
                Resultado<Categoria>.Error(ErroresCatalogo.CodigoDuplicado, "Ya existe una categoría con ese código."),
            ActualizacionCategoria.PadreInexistente =>
                Resultado<Categoria>.Error(ErroresCatalogo.ReferenciaInvalida, "La categoría superior indicada no existe."),
            _ =>
                Resultado<Categoria>.Error(
                    ErroresCatalogo.CicloDeCategorias,
                    "La categoría superior indicada haría que la jerarquía se cierre sobre sí misma.")
        };
    }

    public async Task<Resultado> CambiarEstadoAsync(
        int idCategoria,
        bool activo,
        CancellationToken cancellationToken = default)
    {
        var cambiada = await repository.CambiarEstadoAsync(idCategoria, activo, cancellationToken);
        return cambiada
            ? Resultado.Exito()
            : Resultado.Error(ErroresCatalogo.NoEncontrado, "La categoría no existe.");
    }
}

public sealed class MarcaService
{
    private readonly IMarcaRepository repository;

    public MarcaService(IMarcaRepository repository)
    {
        this.repository = repository;
    }

    public Task<IReadOnlyList<Marca>> ListarAsync(
        bool soloActivas,
        CancellationToken cancellationToken = default)
    {
        return repository.ListarAsync(soloActivas, cancellationToken);
    }

    public async Task<Resultado<Marca>> CrearAsync(
        MarcaRequest request,
        CancellationToken cancellationToken = default)
    {
        var codigo = Normalizacion.Codigo(request.Codigo!);
        var nombre = Normalizacion.Texto(request.Nombre!);
        if (codigo.Length == 0 || nombre.Length == 0)
        {
            return Resultado<Marca>.Error(
                ErroresCatalogo.DatosInvalidos,
                "El código y el nombre no pueden quedar vacíos tras normalizarlos.");
        }

        var id = await repository.CrearAsync(codigo, nombre, cancellationToken);
        if (id is null)
        {
            return Resultado<Marca>.Error(
                ErroresCatalogo.CodigoDuplicado,
                "Ya existe una marca con ese código.");
        }

        var creada = await repository.ObtenerAsync(id.Value, cancellationToken);
        return Resultado<Marca>.Exito(creada!);
    }

    public async Task<Resultado<Marca>> ActualizarAsync(
        int idMarca,
        MarcaRequest request,
        CancellationToken cancellationToken = default)
    {
        var codigo = Normalizacion.Codigo(request.Codigo!);
        var nombre = Normalizacion.Texto(request.Nombre!);
        var actualizada = await repository.ActualizarAsync(idMarca, codigo, nombre, cancellationToken);
        if (!actualizada)
        {
            return Resultado<Marca>.Error(ErroresCatalogo.NoEncontrado, "La marca no existe.");
        }

        var marca = await repository.ObtenerAsync(idMarca, cancellationToken);
        return Resultado<Marca>.Exito(marca!);
    }

    public async Task<Resultado> CambiarEstadoAsync(
        int idMarca,
        bool activo,
        CancellationToken cancellationToken = default)
    {
        var cambiada = await repository.CambiarEstadoAsync(idMarca, activo, cancellationToken);
        return cambiada
            ? Resultado.Exito()
            : Resultado.Error(ErroresCatalogo.NoEncontrado, "La marca no existe.");
    }
}
