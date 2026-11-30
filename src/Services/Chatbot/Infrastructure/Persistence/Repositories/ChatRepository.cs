using Application.Chats;
using Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Chatbot.Infrastructure.Persistence.Repositories;

public class ChatRepository(AppDbContext db) : IChatRepository
{
    public async Task AddChatAsync(Chat chat, CancellationToken cancellationToken)
    {
        db.Chats.Add(chat);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Chat>> ListarChatsAsync(Guid usuarioId, CancellationToken cancellationToken)
    {
        return await db.Chats
            .AsNoTracking()
            .Where(c => c.UsuarioId == usuarioId)
            .OrderByDescending(c => c.FechaInicio)
            .ToListAsync(cancellationToken);
    }

    public Task<Chat?> ObtenerChatAsync(Guid chatId, Guid usuarioId, CancellationToken cancellationToken)
    {
        return db.Chats
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == chatId && c.UsuarioId == usuarioId, cancellationToken);
    }

    public async Task<IReadOnlyList<Mensaje>> ObtenerMensajesAsync(
        Guid chatId, int limite, CancellationToken cancellationToken)
    {
        // Se piden los más recientes y se devuelven en orden cronológico.
        var recientes = await db.Mensajes
            .AsNoTracking()
            .Where(m => m.ChatId == chatId)
            .OrderByDescending(m => m.Fecha)
            .Take(limite)
            .ToListAsync(cancellationToken);

        recientes.Reverse();
        return recientes;
    }

    public Task<bool> RenombrarAsync(Guid usuarioId, Guid chatId, string titulo, CancellationToken ct) =>
        ModificarChatAsync(usuarioId, chatId, titulo, ct);
    public async Task<bool> AsignarTituloAutomaticoAsync(Guid usuarioId, Guid chatId, string titulo, CancellationToken ct) =>
        await db.Chats.Where(c => c.Id == chatId && c.UsuarioId == usuarioId && (c.Titulo == null || c.Titulo == ""))
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Titulo, titulo), ct) == 1;
    private async Task<bool> ModificarChatAsync(Guid usuarioId, Guid chatId, string titulo, CancellationToken ct) =>
        await db.Chats.Where(c => c.UsuarioId == usuarioId && c.Id == chatId)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Titulo, titulo), ct) == 1;
    public async Task<bool> EliminarAsync(Guid usuarioId, Guid chatId, CancellationToken ct) =>
        await db.Chats.Where(c => c.UsuarioId == usuarioId && c.Id == chatId).ExecuteDeleteAsync(ct) == 1;
    public async Task GuardarTurnoAsync(IEnumerable<Mensaje> mensajes, IReadOnlyList<PropuestaCvChat> propuestas, CancellationToken ct)
    {
        db.Mensajes.AddRange(mensajes);
        db.PropuestasCvChat.AddRange(propuestas);
        await db.SaveChangesAsync(ct);
    }
    public async Task<IReadOnlyList<ResumenPropuestaCv>?> ListarPropuestasAsync(Guid usuarioId, Guid chatId, CancellationToken ct)
    {
        if (!await db.Chats.AnyAsync(c => c.Id == chatId && c.UsuarioId == usuarioId, ct)) return null;
        return await db.PropuestasCvChat.AsNoTracking().Where(p => p.ChatId == chatId)
            .OrderBy(p => p.FechaUtc).Select(p => new ResumenPropuestaCv(p.Id, p.MensajeId, p.CvId, p.Titulo, p.Estado, p.FechaUtc)).ToListAsync(ct);
    }
    public Task<PropuestaCvChat?> ObtenerPropuestaAsync(Guid usuarioId, Guid chatId, Guid propuestaId, CancellationToken ct) =>
        db.PropuestasCvChat.AsNoTracking().FirstOrDefaultAsync(p => p.Id == propuestaId && p.ChatId == chatId &&
            db.Chats.Any(c => c.Id == chatId && c.UsuarioId == usuarioId), ct);
    public async Task<string?> ResolverPropuestaAsync(Guid usuarioId, Guid chatId, Guid propuestaId, bool aprobar,
        Func<PropuestaCvChat, CancellationToken, Task<string>> aplicar, CancellationToken ct)
    {
        // La decisión y la eliminación del chat se serializan con la fila del chat.
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var dueño = await db.Chats.FromSqlInterpolated($"SELECT * FROM chats WHERE \"Id\" = {chatId} AND \"UsuarioId\" = {usuarioId} FOR UPDATE")
            .AsNoTracking().ToListAsync(ct);
        if (dueño.Count != 1) return null;
        var p = await db.PropuestasCvChat.FirstOrDefaultAsync(x => x.Id == propuestaId && x.ChatId == chatId, ct);
        if (p is null) return null;
        var destino = aprobar ? "Aplicada" : "Descartada";
        if (p.Estado == destino) return destino;
        if (p.Estado != "Pendiente") throw new ConflictoPropuestaCvException("La propuesta ya fue resuelta.");
        // Verificar el resultado real también al descartar una propuesta cuyo envío pudo haberse confirmado.
        destino = await aplicar(p, ct);
        p.Estado = destino;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return destino;
    }

    public async Task AddMensajesAsync(IEnumerable<Mensaje> mensajes, CancellationToken cancellationToken)
    {
        db.Mensajes.AddRange(mensajes);
        await db.SaveChangesAsync(cancellationToken);
    }
}
