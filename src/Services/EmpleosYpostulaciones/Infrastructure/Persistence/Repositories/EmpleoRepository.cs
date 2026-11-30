using Application.Empleos;
using Domain.Entities;
using Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace EmpleosYpostulaciones.Infrastructure.Persistence.Repositories;

public class EmpleoRepository(AppDbContext db) : IEmpleoRepository
{
    public Task<OfertaParaIA?> ObtenerParaIaAsync(Guid empleoId, CancellationToken ct = default) =>
        db.Empleos.AsNoTracking().Where(e => e.Id == empleoId &&
            e.Estado == EstadoEmpleo.Publicado &&
            (!e.FechaCierre.HasValue || e.FechaCierre > DateTime.UtcNow))
        .Select(e => new OfertaParaIA(e.Id, e.Titulo, e.Descripcion, e.Requisitos,
            e.Ubicacion, e.Modalidad, e.TipoContrato, e.FechaCierre))
        .FirstOrDefaultAsync(ct);

    private IQueryable<Empleo> Publicados()
    {
        var ahora = DateTime.UtcNow;
        return db.Empleos.AsNoTracking().Where(e => e.Estado == EstadoEmpleo.Publicado &&
            (!e.FechaCierre.HasValue || e.FechaCierre > ahora));
    }

    private IQueryable<Empleo> Filtrar(BuscarEmpleosFiltro filtros)
    {
        var query = Publicados();

        if (!string.IsNullOrWhiteSpace(filtros.Busqueda))
        {
            string texto = $"%{filtros.Busqueda.Trim()}%";

            query = query.Where(e =>
                EF.Functions.ILike(e.Titulo, texto) ||
                EF.Functions.ILike(e.Descripcion, texto) ||
                (e.Requisitos != null &&
                 EF.Functions.ILike(e.Requisitos, texto)));
        }

        if (!string.IsNullOrWhiteSpace(filtros.Ubicacion))
        {
            string lugar = $"%{filtros.Ubicacion.Trim()}%";

            query = query.Where(e =>
                e.Ubicacion != null &&
                EF.Functions.ILike(e.Ubicacion, lugar));
        }

        if (filtros.Modalidad.HasValue)
        {
            query = query.Where(e => e.Modalidad == filtros.Modalidad.Value);
        }

        if (filtros.TipoContrato.HasValue)
        {
            query = query.Where(e => e.TipoContrato == filtros.TipoContrato.Value);
        }

        if (filtros.SalarioMin.HasValue)
        {
            query = query.Where(e =>
                e.SalarioMin.HasValue &&
                e.SalarioMin.Value >= filtros.SalarioMin.Value);
        }

        return query;
    }

    private static IOrderedQueryable<Empleo> Ordenar(IQueryable<Empleo> query, string? orden)
    {
        IOrderedQueryable<Empleo> ordenada = orden?.ToLowerInvariant() switch
        {
            "titulo_asc" => query.OrderBy(e => e.Titulo),
            "titulo_desc" => query.OrderByDescending(e => e.Titulo),
            "fecha_asc" => query.OrderBy(e => e.FechaPublicacion),
            "salario_desc" => query.OrderBy(e => e.SalarioMax == null)
                                  .ThenByDescending(e => e.SalarioMax),
            _ => query.OrderByDescending(e => e.FechaPublicacion)
        };

        return ordenada.ThenBy(e => e.Id);
    }

    public Task<List<EmpleoResultado>> BuscarPublicadosAsync(BuscarEmpleosFiltro filtros, CancellationToken cancellationToken = default) =>
        Proyectar(Ordenar(Filtrar(filtros), filtros.Orden)).ToListAsync(cancellationToken);

    public async Task<PaginaEmpleos> BuscarPaginaAsync(BuscarEmpleosFiltro filtros, int pagina, int porPagina, CancellationToken ct = default)
    {
        var query = Filtrar(filtros);
        var total = await query.CountAsync(ct);
        var ultima = Math.Max(1, (int)Math.Ceiling(total / (double)porPagina));
        pagina = Math.Clamp(pagina, 1, ultima);
        var items = await Proyectar(Ordenar(query, filtros.Orden).Skip((pagina - 1) * porPagina).Take(porPagina)).ToListAsync(ct);
        return new PaginaEmpleos(items, total, pagina, porPagina);
    }

    public Task<List<EmpleoResultado>> BuscarReferenciasAsync(Guid[] ids, CancellationToken ct = default) =>
        Proyectar(Publicados().Where(e => ids.Contains(e.Id))).ToListAsync(ct);

    private static IQueryable<EmpleoResultado> Proyectar(IQueryable<Empleo> query) =>
        query.Select(e => new EmpleoResultado(
                e.Id,
                e.Titulo,
                e.Descripcion,
                e.Requisitos,
                e.Ubicacion,
                e.Modalidad,
                e.TipoContrato,
                e.SalarioMin,
                e.SalarioMax,
                e.FechaPublicacion,
                e.EmpresaId
            ));
}
