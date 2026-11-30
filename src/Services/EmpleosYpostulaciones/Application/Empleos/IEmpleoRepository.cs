namespace Application.Empleos;

public interface IEmpleoRepository
{
    Task<List<EmpleoResultado>> BuscarPublicadosAsync(
        BuscarEmpleosFiltro filtros,
        CancellationToken cancellationToken = default);

    Task<PaginaEmpleos> BuscarPaginaAsync(BuscarEmpleosFiltro filtros, int pagina, int porPagina, CancellationToken ct = default) =>
        throw new NotSupportedException("Busqueda paginada no implementada.");

    Task<List<EmpleoResultado>> BuscarReferenciasAsync(Guid[] ids, CancellationToken ct = default) =>
        throw new NotSupportedException("Consulta de referencias no implementada.");

    Task<OfertaParaIA?> ObtenerParaIaAsync(Guid empleoId, CancellationToken ct = default) =>
        throw new NotSupportedException("Consulta interna de oferta no implementada.");
}
