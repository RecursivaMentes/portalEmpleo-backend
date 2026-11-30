using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace PortalEmpleo.Shared.Notificaciones;

// Se guarda el evento antes de enviarlo. No se guardan las credenciales de transporte.
// La clave del productor coincide con la clave idempotente que valida Usuarios.
public sealed class BandejaEventos(IConfiguration config, ILogger<BandejaEventos> logger)
{
    private NpgsqlConnection CrearConexion() => new(config.GetConnectionString("DefaultConnection") ?? throw new InvalidOperationException("Falta DefaultConnection."));

    public async Task EncolarAsync(Guid usuarioId, string evento, string claveEvento, string mensaje, Guid? conversacionId)
    {
        using var plazo = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await using var db = CrearConexion();
        await db.OpenAsync(plazo.Token);
        await using var comando = new NpgsqlCommand("""
            INSERT INTO bandeja_eventos_notificacion (usuario_id, evento, clave_evento, contenido)
            VALUES (@usuario, @evento, @clave, CAST(@contenido AS jsonb))
            ON CONFLICT (usuario_id, evento, clave_evento) DO NOTHING
            """, db);
        comando.Parameters.AddWithValue("usuario", usuarioId);
        comando.Parameters.AddWithValue("evento", evento);
        comando.Parameters.AddWithValue("clave", claveEvento);
        comando.Parameters.AddWithValue("contenido", JsonSerializer.Serialize(new { usuarioId, evento, claveEvento, mensaje, conversacionId, tipo = 3 }));
        await comando.ExecuteNonQueryAsync(plazo.Token);
    }

    public async Task<bool> EntregarUnoAsync(HttpClient http, string servicio, CancellationToken ct)
    {
        var credencial = config[$"InternalServices:{servicio}:Key"];
        if (string.IsNullOrWhiteSpace(credencial)) return false;
        await using var db = CrearConexion();
        await db.OpenAsync(ct);
        await using var tx = await db.BeginTransactionAsync(ct);
        Guid usuario;
        string evento, clave, contenido;
        int intentos;
        await using (var seleccionar = new NpgsqlCommand("""
            SELECT usuario_id, evento, clave_evento, contenido::text, intentos
            FROM bandeja_eventos_notificacion
            WHERE siguiente_utc <= now()
            ORDER BY siguiente_utc, creada_utc
            LIMIT 1 FOR UPDATE SKIP LOCKED
            """, db, tx))
        await using (var lector = await seleccionar.ExecuteReaderAsync(ct))
        {
            if (!await lector.ReadAsync(ct)) return false;
            usuario = lector.GetGuid(0); evento = lector.GetString(1); clave = lector.GetString(2);
            contenido = lector.GetString(3); intentos = lector.GetInt32(4);
        }
        var entregado = false;
        int? estado = null;
        try
        {
            using var solicitud = new HttpRequestMessage(HttpMethod.Post, "api/notificaciones/internas")
            { Content = new StringContent(contenido, Encoding.UTF8, "application/json") };
            solicitud.Headers.Add("X-Internal-Service", servicio);
            solicitud.Headers.Add("X-Internal-Key", credencial);
            using var plazo = CancellationTokenSource.CreateLinkedTokenSource(ct);
            plazo.CancelAfter(TimeSpan.FromSeconds(3));
            using var respuesta = await http.SendAsync(solicitud, plazo.Token);
            estado = (int)respuesta.StatusCode;
            entregado = respuesta.IsSuccessStatusCode;
        }
        catch (HttpRequestException) { }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
        // Si se interrumpe entre el POST y el DELETE, el siguiente intento usa la misma clave.
        // Mantener una constancia de entrega de N14 para no reenviarlo en cada evaluación.
        await using var actualizar = new NpgsqlCommand(entregado && evento == "N14" ? """
            UPDATE bandeja_eventos_notificacion SET siguiente_utc = 'infinity'::timestamptz
            WHERE usuario_id = @usuario AND evento = @evento AND clave_evento = @clave
            """ : entregado ? """
            DELETE FROM bandeja_eventos_notificacion WHERE usuario_id = @usuario AND evento = @evento AND clave_evento = @clave
            """ : """
            UPDATE bandeja_eventos_notificacion
            SET intentos = LEAST(intentos + 1, 30), siguiente_utc = now() + @segundos * interval '1 second'
            WHERE usuario_id = @usuario AND evento = @evento AND clave_evento = @clave
            """, db, tx);
        actualizar.Parameters.AddWithValue("usuario", usuario);
        actualizar.Parameters.AddWithValue("evento", evento);
        actualizar.Parameters.AddWithValue("clave", clave);
        if (!entregado)
        {
            actualizar.Parameters.AddWithValue("segundos", Math.Min(600, 5 * (1 << Math.Min(intentos, 7))));
            logger.LogWarning("Evento {Evento} pendiente de entrega. HTTP={Estado}, intento={Intento}.", evento, estado, intentos + 1);
        }
        await actualizar.ExecuteNonQueryAsync(ct);
        await tx.CommitAsync(ct);
        if (entregado && evento == "N14")
            logger.LogInformation("N14 entregado a Usuarios. Clave {ClaveEvento}.", clave);
        return true;
    }
}
