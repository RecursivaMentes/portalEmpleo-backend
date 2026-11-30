using Domain.Enums;

namespace Application.Chats;

public record CrearChatRequest(TipoChat Tipo = TipoChat.Asistente);

public record EnviarMensajeRequest(string Contenido);

public record ChatResponse(Guid Id, TipoChat Tipo, DateTime FechaInicio, string? Titulo = null);
public record RenombrarChatRequest(string? Titulo);
public record ResolverPropuestaCvRequest(bool? Aprobar);
public record ResumenPropuestaCv(Guid Id, Guid MensajeId, Guid CvId, string Titulo, string Estado, DateTime FechaUtc);
public sealed class ConflictoPropuestaCvException(string mensaje) : Exception(mensaje) { }

public record MensajeResponse(Guid Id, RolMensaje Rol, string Contenido, DateTime Fecha);

public record EnviarMensajeResponse(MensajeResponse MensajeUsuario, MensajeResponse Respuesta,
    bool PerfilLaboralModificado = false, string? TituloChat = null);
