using PortalEmpleo.Shared.Notificaciones;
using Application.Postulaciones;
using Microsoft.Extensions.Logging;

namespace EmpleosYpostulaciones.Infrastructure.Clients;

public sealed class NotificacionesEventosHttpClient(BandejaEventos bandeja,
    ILogger<NotificacionesEventosHttpClient> logger) : IClienteNotificacionesEventos
{
    public async Task PublicarAsync(Guid usuarioId, string evento, string claveEvento, string mensaje,
        Guid? conversacionId = null)
    {
        try { await bandeja.EncolarAsync(usuarioId, evento, claveEvento, mensaje, conversacionId); }
        catch (Exception ex)
        {
            logger.LogError("No se pudo registrar el evento {Evento} para su entrega: {Tipo}.", evento, ex.GetType().Name);
        }
    }
}
