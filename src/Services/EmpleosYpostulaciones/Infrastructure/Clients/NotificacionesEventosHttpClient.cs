using System.Net.Http.Json;
using Application.Postulaciones;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace EmpleosYpostulaciones.Infrastructure.Clients;

public sealed class NotificacionesEventosHttpClient(HttpClient http, IConfiguration configuracion,
    ILogger<NotificacionesEventosHttpClient> logger) : IClienteNotificacionesEventos
{
    private const string Servicio = "EmpleosYpostulaciones";

    public async Task PublicarAsync(Guid usuarioId, string evento, string claveEvento, string mensaje,
        Guid? conversacionId = null)
    {
        // La operación de negocio ya fue confirmada. No propagar un fallo de notificación.
        try
        {
            var clave = configuracion[$"InternalServices:{Servicio}:Key"];
            if (string.IsNullOrWhiteSpace(clave))
            {
                logger.LogWarning("No se publicó {Evento}: falta la credencial interna de {Servicio}.", evento, Servicio);
                return;
            }
            using var solicitud = new HttpRequestMessage(HttpMethod.Post, "api/notificaciones/internas")
            {
                Content = JsonContent.Create(new { usuarioId, evento, claveEvento, mensaje, conversacionId, tipo = 3 })
            };
            solicitud.Headers.Add("X-Internal-Service", Servicio);
            solicitud.Headers.Add("X-Internal-Key", clave);
            using var plazo = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            using var respuesta = await http.SendAsync(solicitud, plazo.Token);
            if (!respuesta.IsSuccessStatusCode)
                logger.LogWarning("No se publicó {Evento}: Usuarios respondió HTTP {Estado}.", evento, (int)respuesta.StatusCode);
        }
        catch (Exception ex)
        {
            // No registrar el texto de la notificación ni credenciales.
            logger.LogWarning("No se publicó {Evento}: {Error}.", evento, ex.GetType().Name);
        }
    }
}
