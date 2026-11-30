using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace PortalEmpleo.Shared.Notificaciones;

public sealed class EntregaEventosWorker(BandejaEventos bandeja, IHttpClientFactory fabrica, ILogger<EntregaEventosWorker> logger, string servicio) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var espera = TimeSpan.FromSeconds(2);
            try
            {
                using var http = fabrica.CreateClient("NotificacionesEntrega");
                for (int i = 0; i < 20 && !ct.IsCancellationRequested; i++)
                    if (!await bandeja.EntregarUnoAsync(http, servicio, ct)) break;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                logger.LogWarning("Entrega de notificaciones temporalmente indisponible: {Tipo}.", ex.GetType().Name);
                espera = TimeSpan.FromSeconds(10);
            }
            try { await Task.Delay(espera, ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
        }
    }
}
