using Domain.Entities;
using Domain.Enums;

namespace Application.Postulaciones;

public sealed record EstadoOfertaPreparacion(Guid Id, Guid EmpleoId, EstadoPreparacionPostulacion Estado);

public interface IPendientesYPreparacionesRepository
{
    async Task<List<EstadoOfertaPreparacion>> ListarTrabajosVigentesAsync(Guid usuarioId, CancellationToken ct = default) =>
        (await ListarPreparacionesAsync(usuarioId, ct)).Where(x => x.Estado is not (EstadoPreparacionPostulacion.Enviada or EstadoPreparacionPostulacion.Cancelada or EstadoPreparacionPostulacion.Fallida))
            .Select(x => new EstadoOfertaPreparacion(x.Id, x.EmpleoId, x.Estado)).ToList();
    Task<EmpleoPendiente?> ObtenerPendienteAsync(Guid usuarioId, Guid empleoId, CancellationToken ct = default);
    Task<List<EmpleoPendiente>> ListarPendientesAsync(Guid usuarioId, CancellationToken ct = default);
    Task AgregarPendienteAsync(EmpleoPendiente pendiente, CancellationToken ct = default);
    Task EliminarPendienteAsync(EmpleoPendiente pendiente, CancellationToken ct = default);
    Task<bool> GuardarOrdenManualAsync(Guid usuarioId, IReadOnlyList<Guid> ids, CancellationToken ct = default) =>
        throw new NotSupportedException("Orden manual no implementado.");
    Task<Dictionary<Guid, DateTime>> ListarOfertasEnEsperaAsync(Guid usuarioId, CancellationToken ct = default) =>
        Task.FromResult(new Dictionary<Guid, DateTime>());
    Task<List<Guid>> ListarDescartadasAsync(Guid usuarioId, CancellationToken ct = default) =>
        Task.FromResult(new List<Guid>());
    Task DescartarOfertaAsync(Guid usuarioId, Guid empleoId, CancellationToken ct = default) =>
        throw new NotSupportedException("El repositorio no admite exclusión explícita de ofertas.");
    Task RestaurarOfertaAsync(Guid usuarioId, Guid empleoId, CancellationToken ct = default) =>
        throw new NotSupportedException("El repositorio no admite restaurar ofertas.");

    async Task<PreparacionPostulacion?> ObtenerUltimoResultadoAsync(Guid usuarioId, CancellationToken ct = default) =>
        (await ListarPreparacionesAsync(usuarioId, ct)).Where(x =>
            x.Estado is Domain.Enums.EstadoPreparacionPostulacion.PendienteAprobacion or Domain.Enums.EstadoPreparacionPostulacion.PendienteAprobacionCv ||
            (x.Estado == Domain.Enums.EstadoPreparacionPostulacion.Enviada && x.PostulacionId.HasValue))
            .OrderByDescending(x => x.FechaActualizacion).FirstOrDefault();
    async Task<PreparacionPostulacion?> ObtenerUltimaPreparacionAsync(Guid usuarioId, CancellationToken ct = default) =>
        (await ListarPreparacionesAsync(usuarioId, ct)).OrderByDescending(x => x.FechaActualizacion).FirstOrDefault();
    async Task<int> ContarAprobacionesAsync(Guid usuarioId, CancellationToken ct = default) =>
        (await ListarPreparacionesAsync(usuarioId, ct)).Count(x => x.Estado is EstadoPreparacionPostulacion.PendienteAprobacion or EstadoPreparacionPostulacion.PendienteAprobacionCv);
    Task<List<PreparacionPostulacion>> ListarPreparacionesAsync(Guid usuarioId, CancellationToken ct = default);
    Task<PreparacionPostulacion?> ObtenerPreparacionAsync(Guid id, Guid usuarioId, CancellationToken ct = default);
    Task<PreparacionPostulacion?> ObtenerEstadoVigenteAsync(Guid id, Guid usuarioId, CancellationToken ct = default) =>
        ObtenerPreparacionAsync(id, usuarioId, ct);
    Task<PreparacionPostulacion?> ObtenerActivaAsync(Guid usuarioId, CancellationToken ct = default);
    Task<bool> ExistePreparacionNoFinalizadaAsync(Guid usuarioId, Guid empleoId, CancellationToken ct = default);
    Task AgregarPreparacionAsync(PreparacionPostulacion preparacion, CancellationToken ct = default);
    Task GuardarPreparacionAsync(PreparacionPostulacion preparacion, CancellationToken ct = default);
    // El adaptador de producción hace la transición bajo los bloqueos de confirmación.
    Task GuardarCancelacionAsync(PreparacionPostulacion preparacion, CancellationToken ct = default) =>
        GuardarPreparacionAsync(preparacion, ct);
    Task GuardarCancelacionAsync(PreparacionPostulacion preparacion, bool quitarPendiente, CancellationToken ct = default) =>
        quitarPendiente ? throw new NotSupportedException("Cancelación y retiro requieren una operación transaccional.")
            : GuardarCancelacionAsync(preparacion, ct);
    Task GuardarCancelacionAsync(PreparacionPostulacion preparacion, bool quitarPendiente, bool excluirOferta, CancellationToken ct = default) =>
        excluirOferta ? throw new NotSupportedException("Exclusion transaccional no implementada.")
            : GuardarCancelacionAsync(preparacion, quitarPendiente, ct);
}
