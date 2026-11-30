using Domain.Entities;
using Domain.Enums;

namespace Application.Postulaciones;

public interface IClienteNotificacionesEventos
{
    Task PublicarAsync(Guid usuarioId, string evento, string claveEvento, string mensaje, Guid? conversacionId = null);
}

public sealed class NotificacionesPostulaciones(IClienteNotificacionesEventos cliente, IPostulacionRepository repositorio)
{
    private async Task<string> TituloAsync(Guid empleoId)
    {
        try
        {
            using var plazo = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            var oferta = await repositorio.ObtenerEmpleoAsync(empleoId, plazo.Token);
            if (!string.IsNullOrWhiteSpace(oferta?.Titulo))
            {
                var titulo = oferta.Titulo.Trim();
                return titulo.Length > 300 ? titulo[..300] : titulo;
            }
        }
        catch (Exception) { /* La falta del título no debe perder la notificación. */ }
        return "la oferta laboral";
    }

    private async Task PublicarSeguroAsync(Guid usuarioId, string evento, string clave, string mensaje)
    {
        try { await cliente.PublicarAsync(usuarioId, evento, clave, mensaje); }
        catch (Exception ex) { System.Diagnostics.Trace.TraceWarning("No se publicó {0}: {1}.", evento, ex.GetType().Name); }
    }

    public async Task EnviadaAsync(Postulacion postulacion, bool automatica)
    {
        var titulo = await TituloAsync(postulacion.EmpleoId);
        await PublicarSeguroAsync(postulacion.UsuarioId, automatica ? "N02" : "N01", postulacion.Id.ToString("D"),
            automatica ? $"La IA realizó una postulación para {titulo}." : $"Tu postulación para {titulo} fue enviada correctamente.");
    }

    public async Task PreparacionAsync(PreparacionPostulacion prep)
    {
        var evento = prep.Estado switch
        {
            EstadoPreparacionPostulacion.PendienteAprobacion => "N03",
            EstadoPreparacionPostulacion.PendienteAprobacionCv => "N04",
            EstadoPreparacionPostulacion.Fallida when prep.Origen == OrigenPreparacionPostulacion.IniciativaIA => "N05",
            _ => null
        };
        if (evento is null) return;
        var titulo = await TituloAsync(prep.EmpleoId);
        var mensaje = evento switch
        {
            "N03" => $"Tenés una propuesta de postulación para {titulo} pendiente de revisión.",
            "N04" => $"La IA propone modificar tu CV para postularte a {titulo}.",
            _ => $"No se pudo preparar la postulación para {titulo}."
        };
        var clave = evento == "N05" ? prep.Id.ToString("D") : $"{prep.Id:D}:{prep.VersionEdicion}";
        await PublicarSeguroAsync(prep.UsuarioId, evento, clave, mensaje);
    }

    public async Task EstadoAsync(Postulacion postulacion)
    {
        var evento = postulacion.Estado switch
        {
            EstadoPostulacion.EnRevision => "N06", EstadoPostulacion.Entrevista => "N07",
            EstadoPostulacion.Aceptada => "N08", EstadoPostulacion.Rechazada => "N09", _ => null
        };
        if (evento is null) return;
        var titulo = await TituloAsync(postulacion.EmpleoId);
        var mensaje = evento switch
        {
            "N06" => $"Tu postulación para {titulo} está siendo evaluada.",
            "N07" => $"Tu postulación para {titulo} avanzó a la etapa de entrevista.",
            "N08" => $"Tu postulación para {titulo} fue aceptada.",
            _ => $"Tu postulación para {titulo} fue rechazada."
        };
        await PublicarSeguroAsync(postulacion.UsuarioId, evento, postulacion.Id.ToString("D"), mensaje);
    }

    public Task CupoDiarioAsync(Guid usuarioId, DateTime inicioUtc, int limite)
    {
        // Un aviso por día local y límite configurado; cambiar de 7 a 8 permite un nuevo aviso.
        var clave = inicioUtc.ToString("yyyy-MM-ddTHH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)
            + ":" + limite.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return PublicarSeguroAsync(usuarioId, "N14", clave,
            $"Alcanzaste el límite diario de {limite} postulaciones del agente. Las postulaciones automáticas se reanudarán cuando haya cupo disponible.");
    }

    public Task RecomendacionAsync(Guid usuarioId, Empleo oferta, decimal compatibilidad)
    {
        // Usa el umbral de alta compatibilidad que ya muestra Recomendaciones (80%).
        if (compatibilidad < 80m || compatibilidad > 100m) return Task.CompletedTask;
        var titulo = oferta.Titulo?.Trim() ?? "la oferta laboral";
        if (titulo.Length > 300) titulo = titulo[..300];
        return PublicarSeguroAsync(usuarioId, "N10", oferta.Id.ToString("D"),
            $"Encontramos una oferta para {titulo} con {Math.Round(compatibilidad)}% de compatibilidad con tu perfil.");
    }
}
