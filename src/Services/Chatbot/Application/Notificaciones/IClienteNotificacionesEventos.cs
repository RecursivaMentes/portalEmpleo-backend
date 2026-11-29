namespace Application.Notificaciones;

public interface IClienteNotificacionesEventos
{
    Task PublicarAsync(Guid usuarioId, string evento, string claveEvento, string mensaje, Guid? conversacionId = null);
}
