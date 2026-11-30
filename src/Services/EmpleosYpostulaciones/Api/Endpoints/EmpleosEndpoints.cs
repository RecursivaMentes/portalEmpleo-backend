using Application.Empleos;
using Domain.Enums;

namespace EmpleosYpostulaciones.Api.Endpoints;

public static class EmpleosEndpoints
{
    public static void MapEmpleosEndpoints(this WebApplication app)
    {
        app.MapGet("/api/empleos", async (
            EmpleoService servicio,
            string? busqueda,
            string? ubicacion,
            ModalidadTrabajo? modalidad,
            TipoContrato? tipoContrato,
            decimal? salarioMin,
            string? orden,
            CancellationToken cancellationToken
        ) =>
        {
            var filtros = new BuscarEmpleosFiltro(
                busqueda,
                ubicacion,
                modalidad,
                tipoContrato,
                salarioMin,
                orden
            );

            var empleos = await servicio.BuscarEmpleosAsync(
                filtros,
                cancellationToken);

            return Results.Ok(empleos);
        });

        app.MapGet("/api/empleos/paginados", async (
            EmpleoService servicio, string? busqueda, string? ubicacion,
            ModalidadTrabajo? modalidad, TipoContrato? tipoContrato,
            decimal? salarioMin, string? orden, int? pagina, int? porPagina,
            CancellationToken ct) =>
        {
            var numero = pagina ?? 1;
            var cantidad = porPagina ?? 16;
            if (numero < 1 || cantidad < 1 || cantidad > 50)
                return Results.BadRequest(new { message = "La pagina debe ser positiva y la cantidad debe estar entre 1 y 50." });
            var filtros = new BuscarEmpleosFiltro(busqueda, ubicacion, modalidad, tipoContrato, salarioMin, orden);
            return Results.Ok(await servicio.BuscarPaginaAsync(filtros, numero, cantidad, ct));
        });

        app.MapGet("/api/empleos/{id:guid}", async (Guid id, EmpleoService servicio, CancellationToken ct) =>
        {
            var ofertas = await servicio.BuscarReferenciasAsync([id], ct);
            return ofertas.Count == 0
                ? Results.NotFound(new { message = "La oferta ya no esta publicada o no existe." })
                : Results.Ok(ofertas[0]);
        });

        app.MapGet("/api/empleos/referencias", async (string? ids, EmpleoService servicio, CancellationToken ct) =>
        {
            var partes = (ids ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (partes.Length < 1 || partes.Length > 100)
                return Results.BadRequest(new { message = "Envia entre 1 y 100 referencias." });
            var referencias = new Guid[partes.Length];
            for (var i = 0; i < partes.Length; i++)
                if (!Guid.TryParse(partes[i], out referencias[i]) || referencias[i] == Guid.Empty)
                    return Results.BadRequest(new { message = "Identificador de oferta invalido." });
            return Results.Ok(await servicio.BuscarReferenciasAsync(referencias, ct));
        });
    }
}
