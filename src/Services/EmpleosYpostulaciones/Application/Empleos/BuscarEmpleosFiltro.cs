using Domain.Enums;

namespace Application.Empleos;

public record BuscarEmpleosFiltro(
    string? Busqueda,
    string? Ubicacion,
    ModalidadTrabajo? Modalidad,
    TipoContrato? TipoContrato,
    decimal? SalarioMin,
    string? Orden
);

public record PaginaEmpleos(IReadOnlyList<EmpleoResultado> Items, int Total, int Pagina, int PorPagina);
