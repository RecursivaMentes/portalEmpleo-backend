using System.Security.Claims;
using System.Threading.Channels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace PortalEmpleo.Shared.TiempoReal;

public sealed class IdentidadHub : IUserIdProvider
{
    public string? GetUserId(HubConnectionContext connection) => Guid.TryParse(connection.User?.FindFirstValue("sub"), out var id) && id != Guid.Empty ? id.ToString("D") : null;
}

[Authorize]
public sealed class ActualizacionesHub(CanalActualizaciones canal, IConfiguration config) : Hub
{
    public override async Task OnConnectedAsync()
    {
        var request = Context.GetHttpContext()?.Request;
        var origen = request?.Headers["Origin"].ToString().TrimEnd('/');
        var permitido = (config["Frontend:Origin"] ?? "http://localhost:5173").TrimEnd('/');
        if (Context.UserIdentifier is null || (request?.HttpContext.WebSockets.IsWebSocketRequest == true && string.IsNullOrEmpty(origen)) ||
            (!string.IsNullOrEmpty(origen) && !string.Equals(origen, permitido, StringComparison.OrdinalIgnoreCase)))
        { Context.Abort(); return; }
        await base.OnConnectedAsync();
        await Clients.Caller.SendAsync("EstadoCanal", canal.Disponible, Context.ConnectionAborted);
    }
}

// Solo se transmiten invalidaciones; el cliente vuelve a consultar los datos autorizados.
public sealed class CanalActualizaciones
{
    private int disponible;
    public bool Disponible => Volatile.Read(ref disponible) == 1;
    internal void CambiarEstado(bool valor) => Volatile.Write(ref disponible, valor ? 1 : 0);
    internal Channel<(Guid? Usuario, string Evento)> Cola { get; } = Channel.CreateBounded<(Guid?, string)>(new BoundedChannelOptions(2048) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
    public void Publicar(Guid? usuario, string evento) => Cola.Writer.TryWrite((usuario, evento));
}

public sealed class EscuchaCambios(CanalActualizaciones canal, IHubContext<ActualizacionesHub> hub,
    IConfiguration config, ILogger<EscuchaCambios> logger) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken ct) => Task.WhenAll(EscucharAsync(ct), DistribuirAsync(ct));

    private async Task EscucharAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var cadena = config.GetConnectionString("DefaultConnection") ?? throw new InvalidOperationException("Falta conexión de base de datos.");
                // LISTEN requiere una sesión dedicada, no multiplexada.
                var opciones = new NpgsqlConnectionStringBuilder(cadena) { Pooling = false, Multiplexing = false, KeepAlive = 15 };
                await using var conexion = new NpgsqlConnection(opciones.ConnectionString);
                await conexion.OpenAsync(ct);
                conexion.Notification += (_, e) => { if (Guid.TryParse(e.Payload, out var usuario) && usuario != Guid.Empty) canal.Publicar(usuario, "DatosActualizados"); };
                await using (var comando = new NpgsqlCommand("LISTEN recursiva_actualizaciones", conexion)) await comando.ExecuteNonQueryAsync(ct);
                canal.CambiarEstado(true);
                await hub.Clients.All.SendAsync("EstadoCanal", true, ct);
                // LISTEN no reproduce mensajes perdidos: resincronizar tras conectar.
                canal.Publicar(null, "DatosActualizados");
                while (!ct.IsCancellationRequested) await conexion.WaitAsync(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogWarning("Canal de cambios temporalmente indisponible: {Tipo}", ex.GetType().Name); }
            finally
            {
                canal.CambiarEstado(false);
                if (!ct.IsCancellationRequested)
                {
                    try { await hub.Clients.All.SendAsync("EstadoCanal", false, ct); }
                    catch (Exception) when (!ct.IsCancellationRequested) { }
                }
            }
            try { await Task.Delay(TimeSpan.FromSeconds(5), ct); } catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
        }
    }
    private async Task DistribuirAsync(CancellationToken ct)
    {
        await foreach (var item in canal.Cola.Reader.ReadAllAsync(ct))
        {
            try
            {
                var destino = item.Usuario.HasValue ? hub.Clients.User(item.Usuario.Value.ToString("D")) : hub.Clients.All;
                await destino.SendAsync(item.Evento, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested) { logger.LogDebug("No se distribuyó una invalidación: {Tipo}", ex.GetType().Name); }
        }
    }
}

public static class RegistroTiempoReal
{
    public static IServiceCollection AgregarTiempoReal(this IServiceCollection servicios)
    {
        servicios.AddSignalR();
        servicios.AddSingleton<IUserIdProvider, IdentidadHub>();
        servicios.AddSingleton<CanalActualizaciones>();
        servicios.AddHostedService<EscuchaCambios>();
        return servicios;
    }
}
