using Application.Notificaciones;
using Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Usuarios.Infrastructure;

namespace Usuarios.Infrastructure.Persistence.Repositories;

public class NotificacionRepository(AppDbContext db) : INotificacionRepository
{
    public async Task AgregarAsync(
        Notificacion notificacion,
        CancellationToken cancellationToken = default)
    {
        if (notificacion.Evento is not null)
        {
            // El Id determinista es la clave de idempotencia. Una repetición no
            // cambia la fecha, el contenido ni el estado leído de la notificación original.
            await db.Database.ExecuteSqlInterpolatedAsync($@"INSERT INTO notificaciones
                (""Id"", ""UsuarioId"", ""ConversacionId"", ""Tipo"", ""Evento"", ""ReferenciaId"", ""Mensaje"", ""Leido"", ""Fecha"")
                VALUES ({notificacion.Id}, {notificacion.UsuarioId}, CAST({notificacion.ConversacionId} AS uuid),
                    {notificacion.Tipo.ToString()}, {notificacion.Evento}, CAST({notificacion.ReferenciaId} AS uuid), {notificacion.Mensaje}, {notificacion.Leido}, {notificacion.Fecha})
                ON CONFLICT (""Id"") DO UPDATE SET ""ReferenciaId"" = EXCLUDED.""ReferenciaId""
                WHERE notificaciones.""ReferenciaId"" IS NULL AND EXCLUDED.""ReferenciaId"" IS NOT NULL", cancellationToken);
            return;
        }
        await db.Notificaciones.AddAsync(notificacion, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Notificacion>> ObtenerPorUsuarioAsync(
        Guid usuarioId,
        bool soloNoLeidas = false,
        CancellationToken cancellationToken = default)
    {
        var consulta = db.Notificaciones
            .AsNoTracking()
            .Where(n => n.UsuarioId == usuarioId);

        if (soloNoLeidas)
        {
            consulta = consulta.Where(n => !n.Leido);
        }

        return await consulta
            .OrderByDescending(n => n.Fecha)
            .ToListAsync(cancellationToken);
    }

    public Task<int> ContarNoLeidasAsync(
        Guid usuarioId,
        CancellationToken cancellationToken = default)
    {
        return db.Notificaciones.CountAsync(
            n => n.UsuarioId == usuarioId && !n.Leido,
            cancellationToken);
    }

    public Task<Notificacion?> ObtenerPorIdAsync(
        Guid notificacionId,
        Guid usuarioId,
        CancellationToken cancellationToken = default)
    {
        return db.Notificaciones.FirstOrDefaultAsync(
            n => n.Id == notificacionId && n.UsuarioId == usuarioId,
            cancellationToken);
    }

    public async Task MarcarComoLeidaAsync(
        Notificacion notificacion,
        CancellationToken cancellationToken = default)
    {
        notificacion.Leido = true;
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task MarcarTodasComoLeidasAsync(
        Guid usuarioId,
        CancellationToken cancellationToken = default)
    {
        var notificaciones = await db.Notificaciones
            .Where(n => n.UsuarioId == usuarioId && !n.Leido)
            .ToListAsync(cancellationToken);

        foreach (var notificacion in notificaciones)
        {
            notificacion.Leido = true;
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}