using PortalEmpleo.Shared.Authentication;
using Application.Chats;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Chatbot.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/chats")]
public class ChatsController(ChatService chatService) : ControllerBase
{
    private const int MaxLongitudMensaje = 4000;

    [HttpPost]
    public async Task<IActionResult> Crear(
        [FromBody] CrearChatRequest? request,
        CancellationToken cancellationToken)
    {
        if (!TryGetUsuarioId(out var usuarioId)) return TokenInvalido();

        var chat = await chatService.CrearChatAsync(
            usuarioId, request ?? new CrearChatRequest(), cancellationToken);

        return CreatedAtAction(nameof(ObtenerMensajes), new { chatId = chat.Id }, chat);
    }

    [HttpGet]
    public async Task<IActionResult> Listar(CancellationToken cancellationToken)
    {
        if (!TryGetUsuarioId(out var usuarioId)) return TokenInvalido();

        return Ok(await chatService.ListarChatsAsync(usuarioId, cancellationToken));
    }

    [HttpPatch("{chatId:guid}/titulo")]
    public async Task<IActionResult> Renombrar(Guid chatId, [FromBody] RenombrarChatRequest request, CancellationToken ct)
    {
        if (!TryGetUsuarioId(out var usuarioId)) return TokenInvalido();
        var titulo = request.Titulo?.Trim();
        if (string.IsNullOrWhiteSpace(titulo) || titulo.Length > 100) return BadRequest(new { message = "Ingresá un título de 1 a 100 caracteres." });
        return await chatService.RenombrarAsync(usuarioId, chatId, titulo, ct) ? NoContent() : ChatNoEncontrado();
    }
    [HttpDelete("{chatId:guid}")]
    public async Task<IActionResult> Eliminar(Guid chatId, CancellationToken ct)
    {
        if (!TryGetUsuarioId(out var usuarioId)) return TokenInvalido();
        return await chatService.EliminarAsync(usuarioId, chatId, ct) ? NoContent() : ChatNoEncontrado();
    }
    [HttpGet("{chatId:guid}/propuestas-cv")]
    public async Task<IActionResult> ListarPropuestas(Guid chatId, CancellationToken ct)
    {
        if (!TryGetUsuarioId(out var usuarioId)) return TokenInvalido();
        var propuestas = await chatService.ListarPropuestasAsync(usuarioId, chatId, ct);
        return propuestas is null ? ChatNoEncontrado() : Ok(propuestas);
    }
    [HttpGet("{chatId:guid}/propuestas-cv/{propuestaId:guid}")]
    public async Task<IActionResult> ObtenerPropuesta(Guid chatId, Guid propuestaId, CancellationToken ct)
    {
        if (!TryGetUsuarioId(out var usuarioId)) return TokenInvalido();
        var p = await chatService.ObtenerPropuestaAsync(usuarioId, chatId, propuestaId, ct);
        return p is null ? ChatNoEncontrado() : Ok(p);
    }
    [HttpPost("{chatId:guid}/propuestas-cv/{propuestaId:guid}/resolver")]
    public async Task<IActionResult> ResolverPropuesta(Guid chatId, Guid propuestaId, [FromBody] ResolverPropuestaCvRequest request, CancellationToken ct)
    {
        if (!TryGetUsuarioId(out var usuarioId)) return TokenInvalido();
        if (!request.Aprobar.HasValue) return BadRequest(new { message = "Indicá si aprobás o descartás la propuesta." });
        try
        {
            var estado = await chatService.ResolverPropuestaAsync(usuarioId, ObtenerAccessToken(), chatId, propuestaId, request.Aprobar.Value, ct);
            return estado is null ? ChatNoEncontrado() : Ok(new { estado });
        }
        catch (ConflictoPropuestaCvException ex)
        {
            return Conflict(new { message = ex.Message });
        }
    }

    [HttpGet("{chatId:guid}/mensajes")]
    public async Task<IActionResult> ObtenerMensajes(Guid chatId, CancellationToken cancellationToken)
    {
        if (!TryGetUsuarioId(out var usuarioId)) return TokenInvalido();

        var historial = await chatService.ObtenerHistorialAsync(usuarioId, chatId, cancellationToken);

        return historial is null ? ChatNoEncontrado() : Ok(historial);
    }

    [HttpPost("{chatId:guid}/mensajes")]
    public async Task<IActionResult> EnviarMensaje(
        Guid chatId,
        [FromBody] EnviarMensajeRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetUsuarioId(out var usuarioId)) return TokenInvalido();

        if (string.IsNullOrWhiteSpace(request?.Contenido))
        {
            return BadRequest(new { message = "El mensaje no puede estar vacío." });
        }

        if (request.Contenido.Length > MaxLongitudMensaje)
        {
            return BadRequest(new { message = $"El mensaje no puede superar los {MaxLongitudMensaje} caracteres." });
        }

        try
        {
            var respuesta = await chatService.EnviarMensajeAsync(
                usuarioId, ObtenerAccessToken(), chatId, request, cancellationToken);

            return respuesta is null ? ChatNoEncontrado() : Ok(respuesta);
        }
        catch (AsistenteNoDisponibleException)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new
            {
                message = "El asistente no está disponible en este momento. Intenta nuevamente más tarde.",
                codigoError = "IA_NO_DISPONIBLE",
                seguimientoId = HttpContext.TraceIdentifier
            });
        }
    }

    /// <summary>Token de la petición actual, que se reenvía a Usuarios para consultar el perfil.</summary>
    private string ObtenerAccessToken()
    {
        return AuthenticatedToken.Read(Request) ?? string.Empty;
    }

    private bool TryGetUsuarioId(out Guid usuarioId)
    {
        return Guid.TryParse(User.FindFirst("sub")?.Value, out usuarioId);
    }

    private IActionResult TokenInvalido() =>
        Unauthorized(new { message = "Token inválido o no proporcionado." });

    private IActionResult ChatNoEncontrado() =>
        NotFound(new { message = "Chat no encontrado." });
}
