using Domain.Enums;

namespace Application.Postulaciones;

public sealed class SeguimientoPostulacionesService(IPostulacionRepository repositorio,
    NotificacionesPostulaciones? notificaciones = null)
{
    public Task<CopiaHistoricaCv?> ObtenerDocumentoEnviadoAsync(Guid postulacionId,
        Guid actorId, CancellationToken ct = default)
    {
        if (postulacionId == Guid.Empty || actorId == Guid.Empty)
            throw PostulacionException.DatosInvalidos();
        return repositorio.ObtenerDocumentoEnviadoAsync(postulacionId, actorId, ct);
    }

    public async Task<IReadOnlyList<PostulacionResponse>?> VerPorOfertaAsync(Guid ofertaId,
        Guid propietarioId, CancellationToken ct = default)
    {
        if (ofertaId == Guid.Empty || propietarioId == Guid.Empty) throw PostulacionException.DatosInvalidos();
        var posts = await repositorio.ObtenerPorOfertaParaEmpresaAsync(ofertaId, propietarioId, ct);
        return posts?.Select(PostulacionResponse.DesdeEntidad).ToList();
    }

    public async Task<PostulacionResponse?> CambiarAsync(Guid postulacionId, Guid actorId,
        EstadoPostulacion nuevoEstado, CancellationToken ct = default)
    {
        if (postulacionId == Guid.Empty || actorId == Guid.Empty || !Enum.IsDefined(nuevoEstado))
            throw PostulacionException.DatosInvalidos();
        EstadoPostulacion? anterior = null;
        if (notificaciones is not null)
        {
            try { anterior = (await repositorio.ObtenerPorIdAsync(postulacionId, ct))?.Estado; }
            catch (Exception) when (!ct.IsCancellationRequested) { /* No bloquear el cambio de estado. */ }
        }
        var actualizado = await repositorio.CambiarEstadoAsync(postulacionId, actorId, nuevoEstado, ct);
        if (notificaciones is not null && actualizado is not null && anterior.HasValue && anterior.Value != actualizado.Estado)
            await notificaciones.EstadoAsync(actualizado);
        return actualizado is null ? null : PostulacionResponse.DesdeEntidad(actualizado);
    }
}