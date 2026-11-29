using Domain.Entities;
using Domain.Enums;

namespace Application.Postulaciones;

public sealed record EstadoOfertaPostulacion(Guid Id, Guid EmpleoId, EstadoPostulacion Estado);

public interface IPostulacionRepository
{
    async Task<List<EstadoOfertaPostulacion>> ListarEstadosVigentesAsync(Guid usuarioId, CancellationToken ct = default) =>
        (await ObtenerPorUsuarioAsync(usuarioId, ct)).Where(x => x.Estado != EstadoPostulacion.Retirada)
            .Select(x => new EstadoOfertaPostulacion(x.Id, x.EmpleoId, x.Estado)).ToList();
    Task<Empleo?> ObtenerEmpleoAsync(
        Guid empleoId,
        CancellationToken cancellationToken = default);

    Task<bool> ExistePostulacionAsync(
        Guid usuarioId,
        Guid empleoId,
        CancellationToken cancellationToken = default);

    Task ValidarInicioManualAsync(Guid usuarioId, Guid empleoId, CancellationToken ct = default) =>
        Task.CompletedTask;

    Task AgregarAsync(
        Postulacion postulacion,
        CancellationToken cancellationToken = default);

    Task<bool> OcultarParaUsuarioAsync(Guid postulacionId, Guid usuarioId, CancellationToken ct = default) =>
        throw new NotSupportedException();

    Task<List<Postulacion>> ObtenerPorUsuarioAsync(
        Guid usuarioId,
        CancellationToken cancellationToken = default);

    Task<Postulacion?> ObtenerPorIdAsync(
        Guid postulacionId,
        CancellationToken cancellationToken = default);

    // La copia historica se entrega al postulante o al propietario de la oferta.
    Task<CopiaHistoricaCv?> ObtenerDocumentoEnviadoAsync(Guid postulacionId,
        Guid actorId, CancellationToken ct = default) =>
        throw new NotSupportedException("Consulta de documento historico no implementada.");

    Task<List<Postulacion>?> ObtenerPorOfertaParaEmpresaAsync(Guid empleoId,
        Guid propietarioOfertaId, CancellationToken ct = default) =>
        throw new NotSupportedException("El repositorio no implementa consulta de empresa.");
    Task<Postulacion?> CambiarEstadoAsync(Guid postulacionId, Guid actorId,
        EstadoPostulacion nuevo, CancellationToken ct = default) =>
        throw new NotSupportedException("El repositorio no implementa cambios de estado.");
}
