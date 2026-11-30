using System.Security.Cryptography;
using System.Text;
using Application.Auth;
using Domain.Entities;
using Domain.Enums;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Usuarios.Infrastructure.Security;

// Se conserva el historial de hashes hasta el vencimiento para detectar reutilización.
public sealed class SesionesRefresh(IConfiguration config, ITokenService tokens) : ISesionesRefresh
{
    private string Conexion => config.GetConnectionString("DefaultConnection")
        ?? throw new InvalidOperationException("Falta DefaultConnection.");
    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    private static string Generar() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    private static bool Valido(string token) => token.Length == 64 && token.All(Uri.IsHexDigit);

    public async Task<(string Token, DateTime Vencimiento)> CrearAsync(Usuario usuario, CancellationToken ct)
    {
        var token = Generar();
        var vence = DateTime.UtcNow.AddDays(7);
        await using var cn = new NpgsqlConnection(Conexion);
        await cn.OpenAsync(ct);
        // Limpieza acotada: nunca eliminar hashes utilizados antes de que venza su familia.
        await using (var limpiar = new NpgsqlCommand("DELETE FROM sesiones_refresh WHERE hash_token IN (SELECT hash_token FROM sesiones_refresh WHERE vence_utc < now() LIMIT 500)", cn))
            await limpiar.ExecuteNonQueryAsync(ct);
        await using var cmd = new NpgsqlCommand("""
            INSERT INTO sesiones_refresh(hash_token, familia, usuario_id, huella_clave, vence_utc)
            SELECT @hash, @familia, "Id", @huella, @vence FROM usuarios
            WHERE "Id" = @usuario AND "Estado" AND "PasswordHash" = @clave
            """, cn);
        cmd.Parameters.AddWithValue("hash", Hash(token));
        cmd.Parameters.AddWithValue("familia", Guid.NewGuid());
        cmd.Parameters.AddWithValue("huella", Hash(usuario.PasswordHash));
        cmd.Parameters.AddWithValue("vence", vence);
        cmd.Parameters.AddWithValue("usuario", usuario.Id);
        cmd.Parameters.AddWithValue("clave", usuario.PasswordHash);
        if (await cmd.ExecuteNonQueryAsync(ct) != 1)
            throw new InvalidOperationException("La cuenta cambió durante el inicio de sesión.");
        return (token, vence);
    }

    private static async Task<Guid?> BloquearFamiliaAsync(NpgsqlConnection cn, NpgsqlTransaction tx, string hash, CancellationToken ct)
    {
        await using var buscar = new NpgsqlCommand("SELECT familia FROM sesiones_refresh WHERE hash_token = @hash", cn, tx);
        buscar.Parameters.AddWithValue("hash", hash);
        if (await buscar.ExecuteScalarAsync(ct) is not Guid familia) return null;
        await using var bloqueo = new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtextextended(@familia, 0))", cn, tx);
        bloqueo.Parameters.AddWithValue("familia", familia.ToString("D"));
        await bloqueo.ExecuteNonQueryAsync(ct);
        return familia;
    }
    private static async Task RevocarFamiliaAsync(NpgsqlConnection cn, NpgsqlTransaction tx, Guid familia, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("UPDATE sesiones_refresh SET revocada = true WHERE familia = @familia", cn, tx);
        cmd.Parameters.AddWithValue("familia", familia);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<RenovacionRefresh> RenovarAsync(string token, CancellationToken ct)
    {
        if (!Valido(token)) return new(null);
        var hash = Hash(token);
        await using var cn = new NpgsqlConnection(Conexion);
        await cn.OpenAsync(ct);
        await using var tx = await cn.BeginTransactionAsync(ct);
        var familia = await BloquearFamiliaAsync(cn, tx, hash, ct);
        if (familia is null) return new(null);
        Guid usuarioId; string huella, clave, rol; DateTime vence; DateTime? usada; bool revocada, activa;
        await using (var cmd = new NpgsqlCommand("""
            SELECT s.usuario_id, s.huella_clave, s.vence_utc, s.usado_utc, s.revocada,
                   u."PasswordHash", u."Rol", u."Estado"
            FROM sesiones_refresh s JOIN usuarios u ON u."Id" = s.usuario_id WHERE s.hash_token = @hash
            """, cn, tx))
        {
            cmd.Parameters.AddWithValue("hash", hash);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) return new(null);
            usuarioId = r.GetGuid(0); huella = r.GetString(1); vence = r.GetDateTime(2);
            usada = r.IsDBNull(3) ? null : r.GetDateTime(3); revocada = r.GetBoolean(4);
            clave = r.GetString(5); rol = r.GetString(6); activa = r.GetBoolean(7);
        }
        var ahora = DateTime.UtcNow;
        if (revocada || vence <= ahora || !activa || huella != Hash(clave) || !Enum.TryParse<RolUsuario>(rol, out var rolUsuario))
        {
            await RevocarFamiliaAsync(cn, tx, familia.Value, ct);
            await tx.CommitAsync(ct);
            return new(null);
        }
        if (usada.HasValue)
        {
            // Dos pestañas pueden haber enviado la cookie anterior a la vez.
            if (ahora - usada.Value <= TimeSpan.FromSeconds(10)) return new(null, true);
            await RevocarFamiliaAsync(cn, tx, familia.Value, ct);
            await tx.CommitAsync(ct);
            return new(null);
        }
        var nuevo = Generar();
        await using (var cmd = new NpgsqlCommand("""
            UPDATE sesiones_refresh SET usado_utc = @ahora WHERE hash_token = @hash;
            INSERT INTO sesiones_refresh(hash_token, familia, usuario_id, huella_clave, vence_utc)
            VALUES (@nuevo, @familia, @usuario, @huella, @vence);
            """, cn, tx))
        {
            cmd.Parameters.AddWithValue("ahora", ahora); cmd.Parameters.AddWithValue("hash", hash);
            cmd.Parameters.AddWithValue("nuevo", Hash(nuevo)); cmd.Parameters.AddWithValue("familia", familia.Value);
            cmd.Parameters.AddWithValue("usuario", usuarioId); cmd.Parameters.AddWithValue("huella", huella);
            cmd.Parameters.AddWithValue("vence", vence);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        var jwt = tokens.GenerateToken(new Usuario { Id = usuarioId, Rol = rolUsuario });
        await tx.CommitAsync(ct);
        return new(new LoginResponse(jwt.AccessToken, jwt.ExpiresAtUtc) { RefreshToken = nuevo, RefreshExpiresAtUtc = vence });
    }

    public async Task RevocarAsync(string token, CancellationToken ct)
    {
        if (!Valido(token)) return;
        await using var cn = new NpgsqlConnection(Conexion);
        await cn.OpenAsync(ct);
        await using var tx = await cn.BeginTransactionAsync(ct);
        var familia = await BloquearFamiliaAsync(cn, tx, Hash(token), ct);
        if (familia.HasValue) await RevocarFamiliaAsync(cn, tx, familia.Value, ct);
        await tx.CommitAsync(ct);
    }
}
