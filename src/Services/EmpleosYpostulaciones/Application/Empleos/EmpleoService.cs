namespace Application.Empleos;

public class EmpleoService(IEmpleoRepository repositorio)
{
    public Task<OfertaParaIA?> ObtenerParaIaAsync(Guid empleoId, CancellationToken ct = default)
    {
        if (empleoId == Guid.Empty) throw new ArgumentException("EmpleoId obligatorio.");
        return repositorio.ObtenerParaIaAsync(empleoId, ct);
    }

    public Task<PaginaEmpleos> BuscarPaginaAsync(BuscarEmpleosFiltro filtros, int pagina, int porPagina, CancellationToken ct = default)
    {
        if (pagina < 1 || porPagina < 1 || porPagina > 50) throw new ArgumentOutOfRangeException(nameof(pagina));
        return repositorio.BuscarPaginaAsync(filtros, pagina, porPagina, ct);
    }

    public Task<List<EmpleoResultado>> BuscarReferenciasAsync(Guid[] ids, CancellationToken ct = default)
    {
        if (ids.Length > 100) throw new ArgumentException("Maximo 100 referencias.", nameof(ids));
        return repositorio.BuscarReferenciasAsync(ids.Distinct().ToArray(), ct);
    }

    public Task<List<EmpleoResultado>> BuscarEmpleosAsync(
        BuscarEmpleosFiltro filtros,
        CancellationToken cancellationToken = default)
    {
        return repositorio.BuscarPublicadosAsync(filtros, cancellationToken);
    }
}
