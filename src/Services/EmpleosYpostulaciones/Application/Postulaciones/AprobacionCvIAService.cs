using Domain.Entities;
using Domain.Enums;

namespace Application.Postulaciones;

// La IA NUNCA invoca esta operacion. Solo es alcanzable desde una accion
// autenticada del usuario que vio la propuesta persistida.
public sealed class AprobacionCvIAService(
    IPendientesYPreparacionesRepository repositorio,
    IAplicacionCvAprobado aplicacion,
    IConsultasProcesamientoInterno consultas,
    IRegistroProcesamientoAutonomo registro,
    OrdenamientoPendientesService ordenamiento,
    PostulacionService postulaciones,
    IConfirmacionPreparacionRepository confirmacion, NotificacionesPostulaciones? notificaciones = null)
{
    public async Task<PreparacionPostulacion?> AprobarAsync(Guid id, Guid usuarioId,
        int versionVista, CancellationToken ct = default)
    {
        var prep = await repositorio.ObtenerPreparacionAsync(id, usuarioId, ct);
        if (prep is null) return null;
        if (prep.VersionEdicion != versionVista ||
            prep.Estado is not (EstadoPreparacionPostulacion.PendienteAprobacionCv or EstadoPreparacionPostulacion.AplicandoCv) ||
            string.IsNullOrWhiteSpace(prep.CvTextoIAPropuesto) || prep.CambiosPendientes)
            throw PostulacionException.PreparacionDesactualizada();

        // Reclamar la ejecucion de forma optimista: evita aceptar la misma version dos veces.
        if (prep.Estado == EstadoPreparacionPostulacion.PendienteAprobacionCv)
        {
            prep.Estado = EstadoPreparacionPostulacion.AplicandoCv;
            prep.VersionEdicion++;
            prep.FechaActualizacion = DateTime.UtcNow;
            await repositorio.GuardarPreparacionAsync(prep, ct);
        }
        try
        {
            var config = await consultas.ConfiguracionAsync(usuarioId, ct);
            var cv = await aplicacion.AplicarAsync(prep.Id, usuarioId, prep.CvId,
                prep.CvNuevoIAPropuesto, prep.CvTituloIAPropuesto, prep.CvTextoIAPropuesto,
                prep.CvVersionIAOriginal, ct);
            prep.CvId = cv.Id;
            prep.CvTextoIAPropuesto = null;
            prep.CvTituloIAPropuesto = null;
            // Conservar la versión real devuelta por Usuarios tras aplicar el CV.
            prep.CvVersionIAOriginal = cv.Version;
            prep.CvNuevoIAPropuesto = false;
            // El cupo asistido se contabiliza con bloqueo en PostgreSQL DESPUES de
            // resolver la aprobación, nunca antes de guardar el CV.
            prep.VersionEdicion++;
            prep.Estado = ProcesamientoAutonomoService.EnvioSinAprobacionPermitido(config?.Modo)
                ? EstadoPreparacionPostulacion.Enviando : EstadoPreparacionPostulacion.PendienteAprobacion;
            prep.FechaActualizacion = DateTime.UtcNow;
            await repositorio.GuardarPreparacionAsync(prep, ct);
            async Task<PreparacionPostulacion> DejarRevisionAsync()
            {
                if (prep.Estado == EstadoPreparacionPostulacion.Enviando)
                {
                    prep.Estado = EstadoPreparacionPostulacion.PendienteAprobacion;
                    prep.FechaActualizacion = DateTime.UtcNow;
                    await repositorio.GuardarPreparacionAsync(prep, ct);
                }
                if (notificaciones is not null) await notificaciones.PreparacionAsync(prep);
                return prep;
            }
            // La aprobación de CV NO autoriza envío en Asistida ni Desactivada.
            if (prep.Origen == OrigenPreparacionPostulacion.IniciativaIA &&
                prep.ModoEjecucion == "Asistida" && !prep.ContabilizadaEnCupo &&
                prep.Estado == EstadoPreparacionPostulacion.PendienteAprobacion)
            {
                var (i, f) = ProcesamientoAutonomoService.DiaLocalUtc(DateTime.UtcNow,
                    config?.ZonaHoraria);
                if (config is null || !await registro.ReservarCupoPropuestaAsync(prep.Id,
                    usuarioId, config.LimiteDiario, i, f, ct))
                {
                    // El CV ya se aplicó correctamente. No declarar fallida ni
                    // invalidar la preparación por el cupo; dejarla para revisión.
                    prep.Estado = EstadoPreparacionPostulacion.PendienteAprobacion;
                    prep.UltimoError = "No se pudo contabilizar la propuesta asistida por el límite diario.";
                    prep.FechaActualizacion = DateTime.UtcNow;
                    await repositorio.GuardarPreparacionAsync(prep, ct);
                    if (notificaciones is not null) await notificaciones.PreparacionAsync(prep);
                    return prep;
                }
            }
            if (config is null || !ProcesamientoAutonomoService.EnvioSinAprobacionPermitido(config.Modo))
            {
                if (notificaciones is not null) await notificaciones.PreparacionAsync(prep);
                return prep;
            }
            // Una solicitud explicita no consume el limite diario, pero el procesamiento
            // iniciado por la IA debe revalidar cupo, compatibilidad y exclusiones.
            if (prep.Origen == OrigenPreparacionPostulacion.IniciativaIA)
            {
                if (config.LimiteDiario is < 1 or > 15 ||
                    config.CompatibilidadMinima is < 0 or > 100) return await DejarRevisionAsync();
                var (inicio, fin) = ProcesamientoAutonomoService.DiaLocalUtc(DateTime.UtcNow, config.ZonaHoraria);
                if (!prep.ContabilizadaEnCupo && await registro.CupoConsumidoAsync(usuarioId, inicio, fin, ct)
                    >= config.LimiteDiario) return await DejarRevisionAsync();
                if (!await ordenamiento.SigueSeleccionableAsync(usuarioId, prep.EmpleoId, prep.FuenteOferta,
                    config.CompatibilidadMinima, ct)) return await DejarRevisionAsync();
                var oferta = await registro.ObtenerOfertaAsync(prep.EmpleoId, ct);
                if (oferta is null || !ProcesamientoAutonomoService.Elegible(oferta, config.Preferencias,
                    prep.FuenteOferta, DateTime.UtcNow)) return await DejarRevisionAsync();
            }
            var postulacion = await postulaciones.ValidarYConstruirInternoAsync(
                new CrearPostulacionRequest(usuarioId, prep.EmpleoId,
                    cv.Id, prep.TextoPresentacion), ct, cv.Version);
            postulacion.Origen = prep.Origen == OrigenPreparacionPostulacion.IniciativaIA
                ? "Automatica" : "SolicitudUsuario";
            if (prep.Origen == OrigenPreparacionPostulacion.IniciativaIA)
            {
                var (i, f) = ProcesamientoAutonomoService.DiaLocalUtc(DateTime.UtcNow, config.ZonaHoraria);
                await confirmacion.ConfirmarEnvioConCupoAsync(usuarioId, prep.Id,
                    prep.VersionEdicion, postulacion, config.LimiteDiario, i, f, ct);
            }
            else
                await confirmacion.ConfirmarEnvioAutomaticoAsync(usuarioId, prep.Id,
                    prep.VersionEdicion, postulacion, ct);
            if (notificaciones is not null) await notificaciones.EnviadaAsync(postulacion, true);
            return await repositorio.ObtenerPreparacionAsync(id, usuarioId, ct) ?? prep;
        }
        catch (PostulacionException ex) when (ex.CodigoError is
            "DATOS_INVALIDOS" or "CV_NO_ENCONTRADO" or "PREPARACION_DESACTUALIZADA")
        {
            // Solo retroceder si Usuarios rechazó definitivamente la escritura.
            // Si el CV ya fue aplicado y el conflicto ocurrió durante el envio,
            // la preparación debe permanecer lista, nunca pedir otra aprobacion.
            if (prep.Estado == EstadoPreparacionPostulacion.AplicandoCv)
            {
                prep.Estado = EstadoPreparacionPostulacion.PendienteAprobacionCv;
                prep.UltimoError = ex.Message;
                prep.VersionEdicion++;
                prep.FechaActualizacion = DateTime.UtcNow;
                await repositorio.GuardarPreparacionAsync(prep, CancellationToken.None);
            }
            await RecuperarEnvioAsync(id, usuarioId);
            throw;
        }
        catch
        {
            // Si el CV remoto no quedó confirmado, el recuperador conserva la misma operación idempotente.
            await RecuperarEnvioAsync(id, usuarioId);
            throw;
        }
    }

    private async Task RecuperarEnvioAsync(Guid id, Guid usuarioId)
    {
        try
        {
            var vigente = await repositorio.ObtenerEstadoVigenteAsync(id, usuarioId, CancellationToken.None);
            if (vigente?.Estado != EstadoPreparacionPostulacion.Enviando || vigente.PostulacionId.HasValue) return;
            vigente.Estado = EstadoPreparacionPostulacion.PendienteAprobacion;
            vigente.UltimoError = "No se pudo completar el envío. Revisá la preparación.";
            vigente.FechaActualizacion = DateTime.UtcNow;
            await repositorio.GuardarPreparacionAsync(vigente, CancellationToken.None);
            if (notificaciones is not null) await notificaciones.PreparacionAsync(vigente);
        }
        catch { /* Se recuperará en el ciclo de reconciliación. */ }
    }
}