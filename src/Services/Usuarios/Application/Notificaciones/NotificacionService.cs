using Application.Auth;
using Application.Notificaciones.Responses;
using Domain.Entities;
using Domain.Enums;

namespace Application.Notificaciones;

public class NotificacionService(
    INotificacionRepository notificacionRepository,
    IUsuarioRepository usuarioRepository,
    INotificacionQueue notificacionQueue)
{
    public async Task<Guid> CrearAsync(
        Guid usuarioId,
        TipoNotificacion tipo,
        string mensaje,
        Guid? conversacionId = null,
        CancellationToken cancellationToken = default)
    {
        await ValidarUsuarioAsync(usuarioId, cancellationToken);

        if (string.IsNullOrWhiteSpace(mensaje))
            throw new ArgumentException("El mensaje no puede estar vacío.");

        mensaje = mensaje.Trim();

        if (mensaje.Length > 1000)
            throw new ArgumentException("El mensaje no puede superar los 1000 caracteres.");

        var notificacion = new Notificacion
        {
            Id = Guid.NewGuid(),
            UsuarioId = usuarioId,
            ConversacionId = conversacionId,
            Tipo = tipo,
            Mensaje = mensaje,
            Leido = false,
            Fecha = DateTime.UtcNow
        };

        await notificacionQueue.EnqueueAsync(
            notificacion,
            cancellationToken);

        return notificacion.Id;
    }

    // Los eventos confirmados se almacenan directamente y son idempotentes.
    // El endpoint anterior y su cola se conservan para solicitudes sin evento.
    public async Task<Guid> CrearEventoAsync(Guid usuarioId, string fuente, string evento,
        string claveEvento, string mensaje, Guid? conversacionId = null, CancellationToken ct = default)
    {
        var tipo = evento switch
        {
            "N01" or "N02" or "N03" or "N04" or "N05" or "N06" or "N07" or "N08" or "N09" or "N14" => TipoNotificacion.Postulacion,
            "N10" => TipoNotificacion.Recomendacion,
            "N11" or "N12" or "N13" => TipoNotificacion.Sistema,
            _ => throw new ArgumentException("Evento de notificación inválido.")
        };
        if (usuarioId == Guid.Empty || string.IsNullOrWhiteSpace(fuente) ||
            string.IsNullOrWhiteSpace(claveEvento) || claveEvento.Length > 200 ||
            string.IsNullOrWhiteSpace(mensaje) || mensaje.Trim().Length > 1000)
            throw new ArgumentException("Datos de notificación inválidos.");
        await ValidarUsuarioAsync(usuarioId, ct);
        // La misma fuente, usuario, evento y clave siempre producen el mismo Id.
        var bytes = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(
            $"{fuente}|{usuarioId:D}|{evento}|{claveEvento}"));
        var id = new Guid(bytes.AsSpan(0, 16));
        // Los productores existentes usan el GUID del elemento como clave, y
        // las propuestas incluyen además su versión. No se usan textos para navegar.
        Guid? referenciaId = null;
        if (evento is "N01" or "N02" or "N03" or "N04" or "N05" or "N06" or "N07" or "N08" or "N09" or "N10" or "N12")
        {
            if (!Guid.TryParse(claveEvento.Split(':')[0], out var referencia) || referencia == Guid.Empty)
                throw new ArgumentException("Referencia de notificación inválida.");
            referenciaId = referencia;
        }
        await notificacionRepository.AgregarAsync(new Notificacion
        {
            Id = id, UsuarioId = usuarioId, ConversacionId = conversacionId,
            Tipo = tipo, Evento = evento, ReferenciaId = referenciaId, Mensaje = mensaje.Trim(), Leido = false, Fecha = DateTime.UtcNow
        }, ct);
        return id;
    }

    public async Task NotificarCambioContrasenaAsync(Guid usuarioId)
    {
        try
        {
            using var plazo = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await CrearEventoAsync(usuarioId, "Usuarios", "N11", Guid.NewGuid().ToString("D"),
                "Se modificó la contraseña de tu cuenta.", null, plazo.Token);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceWarning("No se pudo guardar el evento N11 ({0}).", ex.GetType().Name);
        }
    }

    public async Task<IReadOnlyList<NotificacionResponse>> ObtenerPorUsuarioAsync(
        Guid usuarioId,
        bool soloNoLeidas = false,
        CancellationToken cancellationToken = default)
    {
        await ValidarUsuarioAsync(usuarioId, cancellationToken);

        var notificaciones = await notificacionRepository.ObtenerPorUsuarioAsync(
            usuarioId,
            soloNoLeidas,
            cancellationToken);

        return notificaciones.Select(n => new NotificacionResponse(
            n.Id,
            n.ConversacionId,
            n.Tipo.ToString(),
            n.Mensaje,
            n.Leido,
            n.Fecha,
            n.Evento,
            n.ReferenciaId
        )).ToList();
    }

    public async Task<int> ContarNoLeidasAsync(
        Guid usuarioId,
        CancellationToken cancellationToken = default)
    {
        await ValidarUsuarioAsync(usuarioId, cancellationToken);

        return await notificacionRepository.ContarNoLeidasAsync(
            usuarioId,
            cancellationToken);
    }

    public async Task<bool> MarcarComoLeidaAsync(
        Guid notificacionId,
        Guid usuarioId,
        CancellationToken cancellationToken = default)
    {
        await ValidarUsuarioAsync(usuarioId, cancellationToken);

        var notificacion = await notificacionRepository.ObtenerPorIdAsync(
            notificacionId,
            usuarioId,
            cancellationToken);

        if (notificacion is null)
            return false;

        if (!notificacion.Leido)
        {
            await notificacionRepository.MarcarComoLeidaAsync(
                notificacion,
                cancellationToken);
        }

        return true;
    }

    public async Task MarcarTodasComoLeidasAsync(
        Guid usuarioId,
        CancellationToken cancellationToken = default)
    {
        await ValidarUsuarioAsync(usuarioId, cancellationToken);

        await notificacionRepository.MarcarTodasComoLeidasAsync(
            usuarioId,
            cancellationToken);
    }

    private async Task ValidarUsuarioAsync(
        Guid usuarioId,
        CancellationToken cancellationToken)
    {
        var usuario = await usuarioRepository.GetByIdAsync(
            usuarioId,
            cancellationToken);

        if (usuario is null || !usuario.Estado)
        {
            throw new InvalidOperationException(
                "El usuario no existe o se encuentra inactivo.");
        }
    }
}