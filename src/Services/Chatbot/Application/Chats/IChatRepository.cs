using Domain.Entities;

namespace Application.Chats;

public interface IChatRepository
{
    Task AddChatAsync(Chat chat, CancellationToken cancellationToken);

    Task<IReadOnlyList<Chat>> ListarChatsAsync(Guid usuarioId, CancellationToken cancellationToken);

    /// <summary>Devuelve el chat solo si pertenece al usuario indicado.</summary>
    Task<Chat?> ObtenerChatAsync(Guid chatId, Guid usuarioId, CancellationToken cancellationToken);

    /// <summary>Devuelve los últimos <paramref name="limite"/> mensajes del chat, en orden cronológico.</summary>
    Task<IReadOnlyList<Mensaje>> ObtenerMensajesAsync(Guid chatId, int limite, CancellationToken cancellationToken);

    Task AddMensajesAsync(IEnumerable<Mensaje> mensajes, CancellationToken cancellationToken);
    Task<bool> RenombrarAsync(Guid usuarioId, Guid chatId, string titulo, CancellationToken ct) => throw new NotSupportedException();
    // No sobrescribir títulos asignados por el usuario ni por otro turno concurrente.
    Task<bool> AsignarTituloAutomaticoAsync(Guid usuarioId, Guid chatId, string titulo, CancellationToken ct) => Task.FromResult(false);
    Task<bool> EliminarAsync(Guid usuarioId, Guid chatId, CancellationToken ct) => throw new NotSupportedException();
    Task GuardarTurnoAsync(IEnumerable<Mensaje> mensajes, IReadOnlyList<PropuestaCvChat> propuestas, CancellationToken ct) =>
        propuestas.Count == 0 ? AddMensajesAsync(mensajes, ct) : throw new NotSupportedException();
    Task<IReadOnlyList<ResumenPropuestaCv>?> ListarPropuestasAsync(Guid usuarioId, Guid chatId, CancellationToken ct) => throw new NotSupportedException();
    Task<PropuestaCvChat?> ObtenerPropuestaAsync(Guid usuarioId, Guid chatId, Guid propuestaId, CancellationToken ct) => throw new NotSupportedException();
    Task<string?> ResolverPropuestaAsync(Guid usuarioId, Guid chatId, Guid propuestaId, bool aprobar,
        Func<PropuestaCvChat, CancellationToken, Task<string>> aplicar, CancellationToken ct) => throw new NotSupportedException();
}
