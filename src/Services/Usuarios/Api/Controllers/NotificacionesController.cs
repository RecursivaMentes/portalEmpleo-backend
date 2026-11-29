using Usuarios.Api.Security;
using Application.Notificaciones;
using Application.Notificaciones.Requests;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;

namespace Usuarios.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/notificaciones")]
public class NotificacionesController(
    NotificacionService notificacionService, IConfiguration configuracion) : ControllerBase
{
    private Guid? ObtenerUsuarioId()
    {
        var userIdToken = User.FindFirst("sub")?.Value;

        if (!Guid.TryParse(userIdToken, out var userId))
            return null;

        return userId;
    }

    [HttpGet]
    public async Task<IActionResult> Obtener(
        [FromQuery] bool soloNoLeidas = false,
        CancellationToken cancellationToken = default)
    {
        var usuarioId = ObtenerUsuarioId();

        if (usuarioId is null)
            return Unauthorized(new { message = "Token inválido." });

        var notificaciones = await notificacionService.ObtenerPorUsuarioAsync(
            usuarioId.Value,
            soloNoLeidas,
            cancellationToken);

        return Ok(notificaciones);
    }

    [HttpGet("no-leidas/count")]
    public async Task<IActionResult> ContarNoLeidas(
        CancellationToken cancellationToken)
    {
        var usuarioId = ObtenerUsuarioId();

        if (usuarioId is null)
            return Unauthorized(new { message = "Token inválido." });

        var cantidad = await notificacionService.ContarNoLeidasAsync(
            usuarioId.Value,
            cancellationToken);

        return Ok(new { cantidad });
    }

    [HttpPatch("{id:guid}/leer")]
    public async Task<IActionResult> MarcarComoLeida(
        Guid id,
        CancellationToken cancellationToken)
    {
        var usuarioId = ObtenerUsuarioId();

        if (usuarioId is null)
            return Unauthorized(new { message = "Token inválido." });

        var exito = await notificacionService.MarcarComoLeidaAsync(
            id,
            usuarioId.Value,
            cancellationToken);

        if (!exito)
            return NotFound(new { message = "Notificación no encontrada." });

        return Ok(new { message = "Notificación marcada como leída." });
    }

    [HttpPatch("leer-todas")]
    public async Task<IActionResult> MarcarTodasComoLeidas(
        CancellationToken cancellationToken)
    {
        var usuarioId = ObtenerUsuarioId();

        if (usuarioId is null)
            return Unauthorized(new { message = "Token inválido." });

        await notificacionService.MarcarTodasComoLeidasAsync(
            usuarioId.Value,
            cancellationToken);

        return Ok(new { message = "Todas las notificaciones fueron marcadas como leídas." });
    }

    [AllowAnonymous]
    [HttpPost("internas")]
    public async Task<IActionResult> CrearInterna(
    [FromBody] CrearNotificacionRequest request,
    CancellationToken cancellationToken)
    {
        if (!AutenticacionInterna.Autorizar(Request, configuracion, "EmpleosYpostulaciones") &&
            !AutenticacionInterna.Autorizar(Request, configuracion, "Recomendaciones") &&
            !AutenticacionInterna.Autorizar(Request, configuracion, "Chatbot"))
{
            return Unauthorized(new { message = "Acceso no autorizado." });
        }

        if (request.Evento is not null || request.ClaveEvento is not null)
        {
            var fuente = Request.Headers["X-Internal-Service"].ToString();
            var permitido = fuente switch
            {
                "EmpleosYpostulaciones" => request.Evento is "N01" or "N02" or "N03" or "N04" or "N05" or "N06" or "N07" or "N08" or "N09" or "N10" or "N14",
                "Recomendaciones" => request.Evento == "N10",
                "Chatbot" => request.Evento is "N12" or "N13",
                _ => false
            };
            if (!permitido) return BadRequest(new { message = "Evento no permitido para este servicio." });
            if (string.IsNullOrWhiteSpace(request.ClaveEvento)) return BadRequest(new { message = "Falta la clave del evento." });
            try
            {
                var eventoId = await notificacionService.CrearEventoAsync(request.UsuarioId, fuente, request.Evento!,
                    request.ClaveEvento, request.Mensaje, request.ConversacionId, cancellationToken);
                return Accepted(new { id = eventoId, message = "Notificación registrada." });
            }
            catch (ArgumentException ex) { return BadRequest(new { message = ex.Message }); }
            catch (InvalidOperationException ex) when (ex.Message == "El usuario no existe o se encuentra inactivo.")
            { return NotFound(new { message = "Usuario no disponible." }); }
        }

        var id = await notificacionService.CrearAsync(
            request.UsuarioId,
            request.Tipo,
            request.Mensaje,
            request.ConversacionId,
            cancellationToken);

        return Accepted(new { id, message = "Notificación recibida." });
    }
}