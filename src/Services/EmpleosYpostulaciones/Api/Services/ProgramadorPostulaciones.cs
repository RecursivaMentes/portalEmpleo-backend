using Application.Postulaciones;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace EmpleosYpostulaciones.Api.Services;

public sealed class ProgramadorPostulaciones(
    IServiceScopeFactory fabrica, IConfiguration configuracion,
    ILogger<ProgramadorPostulaciones> logger, DiagnosticoAgentePostulaciones diagnostico) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // La reconciliacion de aprobaciones de CV SIEMPRE funciona. El envio
        // autonomo permanece sujeto a su propia configuracion.
        var minutos = Math.Clamp(configuracion.GetValue<int?>("PostulacionesIA:IntervaloMinutos") ?? 1, 1, 60);
        logger.LogInformation("Postulaciones IA: integración Chatbot={Integracion}, ciclo autónomo={Procesamiento}, intervalo={Minutos} min.",
            configuracion.GetValue<bool>("PostulacionesIA:IntegracionChatbotHabilitada"),
            configuracion.GetValue<bool>("PostulacionesIA:ProcesamientoHabilitado"), minutos);
        var segundos = Math.Clamp(configuracion.GetValue<int?>("PostulacionesIA:IntervaloSegundos") ?? minutos * 60, 10, 3600);
        logger.LogInformation("Intervalo efectivo del agente: {Segundos} segundos.", segundos);
        // Esperar un intervalo completo después del trabajo, sin ticks acumulados.
        do
        {
            diagnostico.ProgramarProximoCiclo(null);
            try
            {
                using var scope = fabrica.CreateScope();
                var motor = scope.ServiceProvider.GetRequiredService<ProcesamientoAutonomoService>();
                var registro = scope.ServiceProvider.GetRequiredService<IRegistroProcesamientoAutonomo>();
                await registro.RecuperarInterrumpidasAsync(DateTime.UtcNow.AddHours(-2), stoppingToken);
                var aprobaciones = scope.ServiceProvider.GetRequiredService<AprobacionCvIAService>();
                foreach (var pendiente in await registro.ObtenerCvEnAplicacionAsync(
                    DateTime.UtcNow.AddMinutes(-5), stoppingToken))
                {
                    try
                    {
                        await aprobaciones.AprobarAsync(pendiente.Id, pendiente.UsuarioId,
                            pendiente.VersionEdicion, stoppingToken);
                    }
                    catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                    {
                        logger.LogWarning(ex, "Ejecucion CV {PreparacionId} pendiente de reconciliacion.", pendiente.Id);
                    }
                }
                if (configuracion.GetValue<bool>("PostulacionesIA:ProcesamientoHabilitado"))
                {
                    if (!configuracion.GetValue<bool>("PostulacionesIA:IntegracionChatbotHabilitada"))
                    {
                        logger.LogWarning("Ciclo autónomo omitido: la integración con Chatbot está deshabilitada.");
                    }
                    else
                    {
                        logger.LogInformation("Iniciando ciclo de postulaciones autónomas.");
                        var completadas = await motor.EjecutarCicloAsync(stoppingToken);
                        logger.LogInformation("Ciclo de postulaciones autónomas finalizado. Preparaciones completadas: {Cantidad}.", completadas);
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogError(ex, "Error al ejecutar ciclo de postulaciones autonomas."); }
        }
        while (await EsperarIntervaloAsync(segundos, stoppingToken));
    }

    private async Task<bool> EsperarIntervaloAsync(int segundos, CancellationToken ct)
    {
        var fecha = DateTime.UtcNow.AddSeconds(segundos);
        try
        {
            while (DateTime.UtcNow < fecha)
            {
                var usuario = await diagnostico.EsperarAdelantoAsync(fecha, ct);
                if (!usuario.HasValue) break;
                if (!configuracion.GetValue<bool>("PostulacionesIA:ProcesamientoHabilitado") ||
                    !configuracion.GetValue<bool>("PostulacionesIA:IntegracionChatbotHabilitada")) continue;
                try
                {
                    using var scope = fabrica.CreateScope();
                    var motor = scope.ServiceProvider.GetRequiredService<ProcesamientoAutonomoService>();
                    await motor.EjecutarCicloAsync(ct, usuario.Value);
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    logger.LogError(ex, "Error en evaluación adelantada de {UsuarioId}.", usuario.Value);
                }
                finally
                {
                    // No repetir inmediatamente esa cuenta en el ciclo periódico siguiente.
                    diagnostico.RegistrarAdelanto(usuario.Value, DateTime.UtcNow.AddSeconds(segundos));
                }
            }
            return !ct.IsCancellationRequested;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return false; }
        finally { diagnostico.ProgramarProximoCiclo(null); }
    }
}
