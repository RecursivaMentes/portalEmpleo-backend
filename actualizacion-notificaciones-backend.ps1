# Ejecutar desde la raiz del repositorio indicado. No realiza commits ni push.
$ErrorActionPreference = 'Stop'
$branch = [string](git branch --show-current)
if ($LASTEXITCODE -ne 0 -or $branch -ne 'luciano-beizo') { throw 'La rama activa debe ser luciano-beizo.' }
$remote = [string](git remote get-url origin)
if ($LASTEXITCODE -ne 0 -or $remote -notmatch 'portalEmpleo-backend(?:\.git)?/?$') { throw 'Repositorio incorrecto.' }
if (!(Test-Path -LiteralPath 'src' -PathType Container)) { throw 'Ejecutar desde la raiz del repositorio.' }
$original = @{}
$pendientes = @{}
$codificacion = New-Object System.Text.UTF8Encoding($false)
$codificacionBom = New-Object System.Text.UTF8Encoding($true)
function Get-Target([string]$path) {
    if ($pendientes.ContainsKey($path)) { return [string]$pendientes[$path] }
    if (!(Test-Path -LiteralPath $path -PathType Leaf)) { throw "No existe $path" }
    $absolute = (Resolve-Path -LiteralPath $path).Path
    $bytes = [IO.File]::ReadAllBytes($absolute)
    $texto = [IO.File]::ReadAllText($absolute)
    $original[$path] = @{ Bytes = $bytes; CRLF = $texto.Contains("`r`n"); BOM = ($bytes.Length -ge 3 -and $bytes[0] -eq 239 -and $bytes[1] -eq 187 -and $bytes[2] -eq 191) }
    $pendientes[$path] = $texto.Replace("`r`n", "`n").Replace("`r", "`n")
    return [string]$pendientes[$path]
}
function Patch-Text([string]$path, [string]$old, [string]$new, [int]$expected = 1) {
    $texto = Get-Target $path
    $old = $old.Replace("`r`n", "`n")
    $new = $new.Replace("`r`n", "`n")
    $pos = 0; $count = 0
    while (($index = $texto.IndexOf($old, $pos, [StringComparison]::Ordinal)) -ge 0) { $count++; $pos = $index + $old.Length }
    if ($count -ne $expected) { throw "Cambio no aplicado: $path. Se esperaban $expected coincidencias, se encontraron $count. No se escribio ningun archivo. Revisar la version local. Ancla: $($old.Substring(0, [Math]::Min(150, $old.Length)))" }
    $pendientes[$path] = $texto.Replace($old, $new)
}
function Replace-Target([string]$path, [string]$new) {
    $null = Get-Target $path
    $pendientes[$path] = $new.Replace("`r`n", "`n") + "`n"
}
function New-Target([string]$path, [string]$new) {
    if ((Test-Path -LiteralPath $path) -or $pendientes.ContainsKey($path)) { throw "Ya existe $path. No se sobrescribe." }
    $pendientes[$path] = $new.Replace("`r`n", "`n") + "`n"
}
function Write-Targets {
    $escritos = New-Object 'System.Collections.Generic.List[string]'
    try {
        foreach ($path in ($pendientes.Keys | Sort-Object)) {
            $absolute = Join-Path (Get-Location).Path $path
            $dir = Split-Path -Parent $absolute
            if (!(Test-Path -LiteralPath $dir)) { $null = New-Item -ItemType Directory -Path $dir -Force }
            $escritos.Add($path)
            $texto = [string]$pendientes[$path]
            $encoding = $codificacion
            if ($original.ContainsKey($path)) {
                if ($original[$path].CRLF) { $texto = $texto.Replace("`n", "`r`n") }
                if ($original[$path].BOM) { $encoding = $codificacionBom }
            }
            [IO.File]::WriteAllText($absolute, $texto, $encoding)
        }
    } catch {
        foreach ($path in $escritos) {
            $absolute = Join-Path (Get-Location).Path $path
            if ($original.ContainsKey($path)) { [IO.File]::WriteAllBytes($absolute, $original[$path].Bytes) }
            elseif (Test-Path -LiteralPath $absolute) { Remove-Item -LiteralPath $absolute -Force }
        }
        throw
    }
    Write-Host 'Archivos modificados o agregados:' -ForegroundColor Green
    foreach ($path in ($pendientes.Keys | Sort-Object)) { Write-Host "  $path" }
    git diff --stat
    git status --short
    Write-Host 'No se realizo commit ni push. Revisar y validar antes de subir.' -ForegroundColor Cyan
}

if (!( (Get-Target 'src/Services/Usuarios/Domain/Entities/Notificacion.cs').Contains('public string? Evento { get; set; }') )) {

$old = @'
    public TipoNotificacion Tipo { get; set; }
'@
$new = @'
    public TipoNotificacion Tipo { get; set; }
    public string? Evento { get; set; }
'@
Patch-Text 'src/Services/Usuarios/Domain/Entities/Notificacion.cs' $old $new 1

$old = @'
        builder.Property(x => x.Mensaje)
'@
$new = @'
        builder.Property(x => x.Evento).HasMaxLength(3);

        builder.Property(x => x.Mensaje)
'@
Patch-Text 'src/Services/Usuarios/Infrastructure/Persistence/Configurations/NotificacionConfiguration.cs' $old $new 1

$old = @'
    Guid? ConversacionId
);
'@
$new = @'
    Guid? ConversacionId,
    string? Evento = null,
    string? ClaveEvento = null
);
'@
Patch-Text 'src/Services/Usuarios/Application/Requests/CrearNotificacionRequest.cs' $old $new 1

$old = @'
    DateTime Fecha
);
'@
$new = @'
    DateTime Fecha,
    string? Evento = null
);
'@
Patch-Text 'src/Services/Usuarios/Application/Notificaciones/Responses/NotificacionResponse.cs' $old $new 1

$old = @'
            n.Fecha
        )).ToList();
'@
$new = @'
            n.Fecha,
            n.Evento
        )).ToList();
'@
Patch-Text 'src/Services/Usuarios/Application/Notificaciones/NotificacionService.cs' $old $new 1

$old = @'
    public async Task<IReadOnlyList<NotificacionResponse>> ObtenerPorUsuarioAsync(
'@
$new = @'
    // Los eventos confirmados se almacenan directamente y son idempotentes.
    // El endpoint anterior y su cola se conservan para solicitudes sin evento.
    public async Task<Guid> CrearEventoAsync(Guid usuarioId, string fuente, string evento,
        string claveEvento, string mensaje, Guid? conversacionId = null, CancellationToken ct = default)
    {
        var tipo = evento switch
        {
            "N01" or "N02" or "N03" or "N04" or "N05" or "N06" or "N07" or "N08" or "N09" => TipoNotificacion.Postulacion,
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
        await notificacionRepository.AgregarAsync(new Notificacion
        {
            Id = id, UsuarioId = usuarioId, ConversacionId = conversacionId,
            Tipo = tipo, Evento = evento, Mensaje = mensaje.Trim(), Leido = false, Fecha = DateTime.UtcNow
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
'@
Patch-Text 'src/Services/Usuarios/Application/Notificaciones/NotificacionService.cs' $old $new 1

$old = @'
        await db.Notificaciones.AddAsync(notificacion, cancellationToken);
'@
$new = @'
        if (notificacion.Evento is not null)
        {
            // El Id determinista es la clave de idempotencia. Una repetición no
            // cambia la fecha, el contenido ni el estado leído de la notificación original.
            await db.Database.ExecuteSqlInterpolatedAsync($@"INSERT INTO notificaciones
                (""Id"", ""UsuarioId"", ""ConversacionId"", ""Tipo"", ""Evento"", ""Mensaje"", ""Leido"", ""Fecha"")
                VALUES ({notificacion.Id}, {notificacion.UsuarioId}, CAST({notificacion.ConversacionId} AS uuid),
                    {notificacion.Tipo.ToString()}, {notificacion.Evento}, {notificacion.Mensaje}, {notificacion.Leido}, {notificacion.Fecha})
                ON CONFLICT (""Id"") DO NOTHING", cancellationToken);
            return;
        }
        await db.Notificaciones.AddAsync(notificacion, cancellationToken);
'@
Patch-Text 'src/Services/Usuarios/Infrastructure/Persistence/Repositories/NotificacionRepository.cs' $old $new 1

$old = @'
        var id = await notificacionService.CrearAsync(
            request.UsuarioId,
'@
$new = @'
        if (request.Evento is not null || request.ClaveEvento is not null)
        {
            var fuente = Request.Headers["X-Internal-Service"].ToString();
            var permitido = fuente switch
            {
                "EmpleosYpostulaciones" => request.Evento is "N01" or "N02" or "N03" or "N04" or "N05" or "N06" or "N07" or "N08" or "N09" or "N10",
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
'@
Patch-Text 'src/Services/Usuarios/Api/Controllers/NotificacionesController.cs' $old $new 1

$old = @'
                    b.Property<Guid?>("ConversacionId")
                        .HasColumnType("uuid");

                    b.Property<DateTime>("Fecha")
'@
$new = @'
                    b.Property<Guid?>("ConversacionId")
                        .HasColumnType("uuid");

                    b.Property<string>("Evento")
                        .HasMaxLength(3)
                        .HasColumnType("character varying(3)");

                    b.Property<DateTime>("Fecha")
'@
Patch-Text 'src/Services/Usuarios/Infrastructure/Migrations/AppDbContextModelSnapshot.cs' $old $new 1

$new = @'
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.Migrations
{
    public partial class NotificacionesEventos : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(name: "Evento", table: "notificaciones",
                type: "character varying(3)", maxLength: 3, nullable: true);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "Evento", table: "notificaciones");
        }
    }
}
'@
New-Target 'src/Services/Usuarios/Infrastructure/Migrations/20261129214500_NotificacionesEventos.cs' $new

$snapshot = Get-Target 'src/Services/Usuarios/Infrastructure/Migrations/AppDbContextModelSnapshot.cs'
$designer = $snapshot.Replace('using Microsoft.EntityFrameworkCore.Infrastructure;', "using Microsoft.EntityFrameworkCore.Infrastructure;`nusing Microsoft.EntityFrameworkCore.Migrations;")
$designer = $designer.Replace('partial class AppDbContextModelSnapshot : ModelSnapshot', "[Migration(`"20261129214500_NotificacionesEventos`")]`n    partial class NotificacionesEventos")
$designer = $designer.Replace('protected override void BuildModel(ModelBuilder modelBuilder)', 'protected override void BuildTargetModel(ModelBuilder modelBuilder)')
if (!$designer.Contains('[Migration("20261129214500_NotificacionesEventos")]') -or !$designer.Contains('BuildTargetModel')) { throw 'No se pudo generar el designer de la migracion.' }
New-Target 'src/Services/Usuarios/Infrastructure/Migrations/20261129214500_NotificacionesEventos.Designer.cs' $designer
$old = @'
    IEmailService emailService)
'@
$new = @'
    IEmailService emailService,
    Application.Notificaciones.NotificacionService? notificaciones = null)
'@
Patch-Text 'src/Services/Usuarios/Application/Auth/AuthService.cs' $old $new 1

$old = @'
        await usuarios.UpdateAsync(
            user,
            cancellationToken);

        return true;
'@
$new = @'
        await usuarios.UpdateAsync(
            user,
            cancellationToken);
        if (notificaciones is not null) await notificaciones.NotificarCambioContrasenaAsync(user.Id);

        return true;
'@
Patch-Text 'src/Services/Usuarios/Application/Auth/AuthService.cs' $old $new 1

$old = @'
        return await usuarios.UpdatePasswordIfUnchangedAsync(
            usuario.Id,
            usuario.PasswordHash,
            newPasswordHash,
            cancellationToken);
'@
$new = @'
        var actualizado = await usuarios.UpdatePasswordIfUnchangedAsync(
            usuario.Id,
            usuario.PasswordHash,
            newPasswordHash,
            cancellationToken);
        if (actualizado && notificaciones is not null) await notificaciones.NotificarCambioContrasenaAsync(usuario.Id);
        return actualizado;
'@
Patch-Text 'src/Services/Usuarios/Application/Auth/AuthService.cs' $old $new 1

$new = @'
using Domain.Entities;
using Domain.Enums;

namespace Application.Postulaciones;

public interface IClienteNotificacionesEventos
{
    Task PublicarAsync(Guid usuarioId, string evento, string claveEvento, string mensaje, Guid? conversacionId = null);
}

public sealed class NotificacionesPostulaciones(IClienteNotificacionesEventos cliente, IPostulacionRepository repositorio)
{
    private async Task<string> TituloAsync(Guid empleoId)
    {
        try
        {
            using var plazo = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            var oferta = await repositorio.ObtenerEmpleoAsync(empleoId, plazo.Token);
            if (!string.IsNullOrWhiteSpace(oferta?.Titulo))
            {
                var titulo = oferta.Titulo.Trim();
                return titulo.Length > 300 ? titulo[..300] : titulo;
            }
        }
        catch (Exception) { /* La falta del título no debe perder la notificación. */ }
        return "la oferta laboral";
    }

    private async Task PublicarSeguroAsync(Guid usuarioId, string evento, string clave, string mensaje)
    {
        try { await cliente.PublicarAsync(usuarioId, evento, clave, mensaje); }
        catch (Exception ex) { System.Diagnostics.Trace.TraceWarning("No se publicó {0}: {1}.", evento, ex.GetType().Name); }
    }

    public async Task EnviadaAsync(Postulacion postulacion, bool automatica)
    {
        var titulo = await TituloAsync(postulacion.EmpleoId);
        await PublicarSeguroAsync(postulacion.UsuarioId, automatica ? "N02" : "N01", postulacion.Id.ToString("D"),
            automatica ? $"La IA realizó una postulación para {titulo}." : $"Tu postulación para {titulo} fue enviada correctamente.");
    }

    public async Task PreparacionAsync(PreparacionPostulacion prep)
    {
        var evento = prep.Estado switch
        {
            EstadoPreparacionPostulacion.PendienteAprobacion => "N03",
            EstadoPreparacionPostulacion.PendienteAprobacionCv => "N04",
            EstadoPreparacionPostulacion.Fallida when prep.Origen == OrigenPreparacionPostulacion.IniciativaIA => "N05",
            _ => null
        };
        if (evento is null) return;
        var titulo = await TituloAsync(prep.EmpleoId);
        var mensaje = evento switch
        {
            "N03" => $"Tenés una propuesta de postulación para {titulo} pendiente de revisión.",
            "N04" => $"La IA propone modificar tu CV para postularte a {titulo}.",
            _ => $"No se pudo preparar la postulación para {titulo}."
        };
        var clave = evento == "N05" ? prep.Id.ToString("D") : $"{prep.Id:D}:{prep.VersionEdicion}";
        await PublicarSeguroAsync(prep.UsuarioId, evento, clave, mensaje);
    }

    public async Task EstadoAsync(Postulacion postulacion)
    {
        var evento = postulacion.Estado switch
        {
            EstadoPostulacion.EnRevision => "N06", EstadoPostulacion.Entrevista => "N07",
            EstadoPostulacion.Aceptada => "N08", EstadoPostulacion.Rechazada => "N09", _ => null
        };
        if (evento is null) return;
        var titulo = await TituloAsync(postulacion.EmpleoId);
        var mensaje = evento switch
        {
            "N06" => $"Tu postulación para {titulo} está siendo evaluada.",
            "N07" => $"Tu postulación para {titulo} avanzó a la etapa de entrevista.",
            "N08" => $"Tu postulación para {titulo} fue aceptada.",
            _ => $"Tu postulación para {titulo} fue rechazada."
        };
        await PublicarSeguroAsync(postulacion.UsuarioId, evento, postulacion.Id.ToString("D"), mensaje);
    }

    public Task RecomendacionAsync(Guid usuarioId, Empleo oferta, decimal compatibilidad)
    {
        // Usa el umbral de alta compatibilidad que ya muestra Recomendaciones (80%).
        if (compatibilidad < 80m || compatibilidad > 100m) return Task.CompletedTask;
        var titulo = oferta.Titulo?.Trim() ?? "la oferta laboral";
        if (titulo.Length > 300) titulo = titulo[..300];
        return PublicarSeguroAsync(usuarioId, "N10", oferta.Id.ToString("D"),
            $"Encontramos una oferta para {titulo} con {Math.Round(compatibilidad)}% de compatibilidad con tu perfil.");
    }
}
'@
New-Target 'src/Services/EmpleosYpostulaciones/Application/Postulaciones/NotificacionesPostulaciones.cs' $new

$new = @'
using System.Net.Http.Json;
using Application.Postulaciones;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace EmpleosYpostulaciones.Infrastructure.Clients;

public sealed class NotificacionesEventosHttpClient(HttpClient http, IConfiguration configuracion,
    ILogger<NotificacionesEventosHttpClient> logger) : IClienteNotificacionesEventos
{
    private const string Servicio = "EmpleosYpostulaciones";

    public async Task PublicarAsync(Guid usuarioId, string evento, string claveEvento, string mensaje,
        Guid? conversacionId = null)
    {
        // La operación de negocio ya fue confirmada. No propagar un fallo de notificación.
        try
        {
            var clave = configuracion[$"InternalServices:{Servicio}:Key"];
            if (string.IsNullOrWhiteSpace(clave))
            {
                logger.LogWarning("No se publicó {Evento}: falta la credencial interna de {Servicio}.", evento, Servicio);
                return;
            }
            using var solicitud = new HttpRequestMessage(HttpMethod.Post, "api/notificaciones/internas")
            {
                Content = JsonContent.Create(new { usuarioId, evento, claveEvento, mensaje, conversacionId, tipo = 3 })
            };
            solicitud.Headers.Add("X-Internal-Service", Servicio);
            solicitud.Headers.Add("X-Internal-Key", clave);
            using var plazo = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            using var respuesta = await http.SendAsync(solicitud, plazo.Token);
            if (!respuesta.IsSuccessStatusCode)
                logger.LogWarning("No se publicó {Evento}: Usuarios respondió HTTP {Estado}.", evento, (int)respuesta.StatusCode);
        }
        catch (Exception ex)
        {
            // No registrar el texto de la notificación ni credenciales.
            logger.LogWarning("No se publicó {Evento}: {Error}.", evento, ex.GetType().Name);
        }
    }
}
'@
New-Target 'src/Services/EmpleosYpostulaciones/Infrastructure/Clients/NotificacionesEventosHttpClient.cs' $new

$old = @'
builder.Services.AddScoped<PostulacionService>();
'@
$new = @'
builder.Services.AddScoped<PostulacionService>();
builder.Services.AddScoped<NotificacionesPostulaciones>();
builder.Services.AddHttpClient<IClienteNotificacionesEventos, NotificacionesEventosHttpClient>(client =>
{
    client.BaseAddress = new Uri((builder.Configuration["Services:Usuarios:BaseUrl"]
        ?? throw new InvalidOperationException("Falta Services:Usuarios:BaseUrl")).TrimEnd('/') + "/");
    client.Timeout = TimeSpan.FromSeconds(3);
});
'@
Patch-Text 'src/Services/EmpleosYpostulaciones/Api/Program.cs' $old $new 1

$old = @'
    ICopiaHistoricaCv? copiaHistorica = null)
'@
$new = @'
    ICopiaHistoricaCv? copiaHistorica = null, NotificacionesPostulaciones? notificaciones = null)
'@
Patch-Text 'src/Services/EmpleosYpostulaciones/Application/Postulaciones/PostulacionService.cs' $old $new 1

$old = @'
        await repository.AgregarAsync(creada, cancellationToken);
'@
$new = @'
        await repository.AgregarAsync(creada, cancellationToken);
        if (notificaciones is not null) await notificaciones.EnviadaAsync(creada, false);
'@
Patch-Text 'src/Services/EmpleosYpostulaciones/Application/Postulaciones/PostulacionService.cs' $old $new 1

$old = @'
public sealed class SeguimientoPostulacionesService(IPostulacionRepository repositorio)
'@
$new = @'
public sealed class SeguimientoPostulacionesService(IPostulacionRepository repositorio,
    NotificacionesPostulaciones? notificaciones = null)
'@
Patch-Text 'src/Services/EmpleosYpostulaciones/Application/Postulaciones/SeguimientoPostulacionesService.cs' $old $new 1

$old = @'
        var actualizado = await repositorio.CambiarEstadoAsync(postulacionId, actorId, nuevoEstado, ct);
'@
$new = @'
        EstadoPostulacion? anterior = null;
        if (notificaciones is not null)
        {
            try { anterior = (await repositorio.ObtenerPorIdAsync(postulacionId, ct))?.Estado; }
            catch (Exception) when (!ct.IsCancellationRequested) { /* No bloquear el cambio de estado. */ }
        }
        var actualizado = await repositorio.CambiarEstadoAsync(postulacionId, actorId, nuevoEstado, ct);
        if (notificaciones is not null && actualizado is not null && anterior.HasValue && anterior.Value != actualizado.Estado)
            await notificaciones.EstadoAsync(actualizado);
'@
Patch-Text 'src/Services/EmpleosYpostulaciones/Application/Postulaciones/SeguimientoPostulacionesService.cs' $old $new 1

$old = @'
    IConfirmacionPreparacionRepository confirmacion)
'@
$new = @'
    IConfirmacionPreparacionRepository confirmacion, NotificacionesPostulaciones? notificaciones = null)
'@
Patch-Text 'src/Services/EmpleosYpostulaciones/Application/Postulaciones/RevisionPreparacionesService.cs' $old $new 1

$old = @'
        return await confirmacion.ConfirmarEnvioAsync(usuarioId, id, versionValidada, postulacion, ct);
'@
$new = @'
        var enviada = await confirmacion.ConfirmarEnvioAsync(usuarioId, id, versionValidada, postulacion, ct);
        if (notificaciones is not null) await notificaciones.EnviadaAsync(enviada, false);
        return enviada;
'@
Patch-Text 'src/Services/EmpleosYpostulaciones/Application/Postulaciones/RevisionPreparacionesService.cs' $old $new 1

$old = @'
    IConfirmacionPreparacionRepository confirmacion)
'@
$new = @'
    IConfirmacionPreparacionRepository confirmacion, NotificacionesPostulaciones? notificaciones = null)
'@
Patch-Text 'src/Services/EmpleosYpostulaciones/Application/Postulaciones/SolicitudUsuarioIAService.cs' $old $new 1

$old = @'
            await repositorio.GuardarPreparacionAsync(actual, ct);
            if (actual.Estado == EstadoPreparacionPostulacion.PendienteAprobacionCv)
'@
$new = @'
            await repositorio.GuardarPreparacionAsync(actual, ct);
            if (notificaciones is not null) await notificaciones.PreparacionAsync(actual);
            if (actual.Estado == EstadoPreparacionPostulacion.PendienteAprobacionCv)
'@
Patch-Text 'src/Services/EmpleosYpostulaciones/Application/Postulaciones/SolicitudUsuarioIAService.cs' $old $new 1

$old = @'
                    actual.Estado = EstadoPreparacionPostulacion.PendienteAprobacion;
                    await repositorio.GuardarPreparacionAsync(actual, ct);
'@
$new = @'
                    actual.Estado = EstadoPreparacionPostulacion.PendienteAprobacion;
                    await repositorio.GuardarPreparacionAsync(actual, ct);
                    if (notificaciones is not null) await notificaciones.PreparacionAsync(actual);
'@
Patch-Text 'src/Services/EmpleosYpostulaciones/Application/Postulaciones/SolicitudUsuarioIAService.cs' $old $new 1

$old = @'
            await confirmacion.ConfirmarEnvioAutomaticoAsync(usuarioId, actual.Id,
                actual.VersionEdicion, postulacion, ct);
            return await preparaciones.ObtenerAsync
'@
$new = @'
            await confirmacion.ConfirmarEnvioAutomaticoAsync(usuarioId, actual.Id,
                actual.VersionEdicion, postulacion, ct);
            if (notificaciones is not null) await notificaciones.EnviadaAsync(postulacion, true);
            return await preparaciones.ObtenerAsync
'@
Patch-Text 'src/Services/EmpleosYpostulaciones/Application/Postulaciones/SolicitudUsuarioIAService.cs' $old $new 1

$old = @'
    IPreparadorPostulacionesIA preparador)
'@
$new = @'
    IPreparadorPostulacionesIA preparador, NotificacionesPostulaciones? notificaciones = null)
'@
Patch-Text 'src/Services/EmpleosYpostulaciones/Application/Postulaciones/RevisionIAService.cs' $old $new 1

$old = @'
            await repo.GuardarPreparacionAsync(vigente, ct);
            return vigente;
'@
$new = @'
            await repo.GuardarPreparacionAsync(vigente, ct);
            if (notificaciones is not null) await notificaciones.PreparacionAsync(vigente);
            return vigente;
'@
Patch-Text 'src/Services/EmpleosYpostulaciones/Application/Postulaciones/RevisionIAService.cs' $old $new 1

$old = @'
    IConfirmacionPreparacionRepository confirmacion)
'@
$new = @'
    IConfirmacionPreparacionRepository confirmacion, NotificacionesPostulaciones? notificaciones = null)
'@
Patch-Text 'src/Services/EmpleosYpostulaciones/Application/Postulaciones/AprobacionCvIAService.cs' $old $new 1

$old = @'
                return prep;
            }
            // La aprobación de CV
'@
$new = @'
                if (notificaciones is not null) await notificaciones.PreparacionAsync(prep);
                return prep;
            }
            // La aprobación de CV
'@
Patch-Text 'src/Services/EmpleosYpostulaciones/Application/Postulaciones/AprobacionCvIAService.cs' $old $new 1

$old = @'
                    await repositorio.GuardarPreparacionAsync(prep, ct);
                    return prep;
                }
            }
            if (config is null || !ProcesamientoAutonomoService.EnvioSinAprobacionPermitido(config.Modo)) return prep;
'@
$new = @'
                    await repositorio.GuardarPreparacionAsync(prep, ct);
                    if (notificaciones is not null) await notificaciones.PreparacionAsync(prep);
                    return prep;
                }
            }
            if (config is null || !ProcesamientoAutonomoService.EnvioSinAprobacionPermitido(config.Modo))
            {
                if (notificaciones is not null) await notificaciones.PreparacionAsync(prep);
                return prep;
            }
'@
Patch-Text 'src/Services/EmpleosYpostulaciones/Application/Postulaciones/AprobacionCvIAService.cs' $old $new 1

$old = @'
            return await repositorio.ObtenerPreparacionAsync(id, usuarioId, ct) ?? prep;
'@
$new = @'
            if (notificaciones is not null) await notificaciones.EnviadaAsync(postulacion, true);
            return await repositorio.ObtenerPreparacionAsync(id, usuarioId, ct) ?? prep;
'@
Patch-Text 'src/Services/EmpleosYpostulaciones/Application/Postulaciones/AprobacionCvIAService.cs' $old $new 1

$old = @'
            await repositorio.GuardarPreparacionAsync(vigente, CancellationToken.None);
        }
        catch { /* Se recuperará
'@
$new = @'
            await repositorio.GuardarPreparacionAsync(vigente, CancellationToken.None);
            if (notificaciones is not null) await notificaciones.PreparacionAsync(vigente);
        }
        catch { /* Se recuperará
'@
Patch-Text 'src/Services/EmpleosYpostulaciones/Application/Postulaciones/AprobacionCvIAService.cs' $old $new 1

$old = @'
    IConfirmacionPreparacionRepository confirmacion, DiagnosticoAgentePostulaciones? diagnostico = null)
'@
$new = @'
    IConfirmacionPreparacionRepository confirmacion, DiagnosticoAgentePostulaciones? diagnostico = null,
    NotificacionesPostulaciones? notificaciones = null)
'@
Patch-Text 'src/Services/EmpleosYpostulaciones/Application/Postulaciones/ProcesamientoAutonomoService.cs' $old $new 1

$old = @'
                iniciado = true;
'@
$new = @'
                iniciado = true;
                if (notificaciones is not null && candidato.FuenteOferta == PreparacionPostulacion.FuenteRecomendaciones)
                    await notificaciones.RecomendacionAsync(usuarioId, oferta, candidato.Compatibilidad);
'@
Patch-Text 'src/Services/EmpleosYpostulaciones/Application/Postulaciones/ProcesamientoAutonomoService.cs' $old $new 1

$old = @'
                        await RegistrarSinBloquear(usuarioId, oferta.Id, actual.Id, "RequiereCv",
'@
$new = @'
                        if (notificaciones is not null) await notificaciones.PreparacionAsync(actual);
                        await RegistrarSinBloquear(usuarioId, oferta.Id, actual.Id, "RequiereCv",
'@
Patch-Text 'src/Services/EmpleosYpostulaciones/Application/Postulaciones/ProcesamientoAutonomoService.cs' $old $new 1

$old = @'
                        await RegistrarSinBloquear(usuarioId, oferta.Id, actual.Id, "PropuestaLista",
'@
$new = @'
                        if (notificaciones is not null) await notificaciones.PreparacionAsync(actual);
                        await RegistrarSinBloquear(usuarioId, oferta.Id, actual.Id, "PropuestaLista",
'@
Patch-Text 'src/Services/EmpleosYpostulaciones/Application/Postulaciones/ProcesamientoAutonomoService.cs' $old $new 1

$old = @'
                        await RegistrarSinBloquear(usuarioId, oferta.Id, actual.Id, "PendienteRevision",
'@
$new = @'
                        if (notificaciones is not null) await notificaciones.PreparacionAsync(actual);
                        await RegistrarSinBloquear(usuarioId, oferta.Id, actual.Id, "PendienteRevision",
'@
Patch-Text 'src/Services/EmpleosYpostulaciones/Application/Postulaciones/ProcesamientoAutonomoService.cs' $old $new 2

$old = @'
                    await confirmacion.ConfirmarEnvioConCupoAsync(usuarioId, actual.Id,
                        actual.VersionEdicion, postulacion, vigente.LimiteDiario,
                        inicio, fin, ct);
                    await RegistrarSinBloquear
'@
$new = @'
                    await confirmacion.ConfirmarEnvioConCupoAsync(usuarioId, actual.Id,
                        actual.VersionEdicion, postulacion, vigente.LimiteDiario,
                        inicio, fin, ct);
                    if (notificaciones is not null) await notificaciones.EnviadaAsync(postulacion, true);
                    await RegistrarSinBloquear
'@
Patch-Text 'src/Services/EmpleosYpostulaciones/Application/Postulaciones/ProcesamientoAutonomoService.cs' $old $new 1

$old = @'
                        await registro.GuardarPreparacionAsync(vigente, CancellationToken.None);
'@
$new = @'
                        await registro.GuardarPreparacionAsync(vigente, CancellationToken.None);
                        if (notificaciones is not null) await notificaciones.PreparacionAsync(vigente);
'@
Patch-Text 'src/Services/EmpleosYpostulaciones/Application/Postulaciones/ProcesamientoAutonomoService.cs' $old $new 1

$new = @'
namespace Application.Notificaciones;

public interface IClienteNotificacionesEventos
{
    Task PublicarAsync(Guid usuarioId, string evento, string claveEvento, string mensaje, Guid? conversacionId = null);
}
'@
New-Target 'src/Services/Chatbot/Application/Notificaciones/IClienteNotificacionesEventos.cs' $new

$new = @'
using System.Net.Http.Json;
using Application.Notificaciones;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Chatbot.Infrastructure.Clients;

public sealed class NotificacionesEventosHttpClient(HttpClient http, IConfiguration configuracion,
    ILogger<NotificacionesEventosHttpClient> logger) : IClienteNotificacionesEventos
{
    private const string Servicio = "Chatbot";

    public async Task PublicarAsync(Guid usuarioId, string evento, string claveEvento, string mensaje,
        Guid? conversacionId = null)
    {
        // La operación de negocio ya fue confirmada. No propagar un fallo de notificación.
        try
        {
            var clave = configuracion[$"InternalServices:{Servicio}:Key"];
            if (string.IsNullOrWhiteSpace(clave))
            {
                logger.LogWarning("No se publicó {Evento}: falta la credencial interna de {Servicio}.", evento, Servicio);
                return;
            }
            using var solicitud = new HttpRequestMessage(HttpMethod.Post, "api/notificaciones/internas")
            {
                Content = JsonContent.Create(new { usuarioId, evento, claveEvento, mensaje, conversacionId, tipo = 3 })
            };
            solicitud.Headers.Add("X-Internal-Service", Servicio);
            solicitud.Headers.Add("X-Internal-Key", clave);
            using var plazo = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            using var respuesta = await http.SendAsync(solicitud, plazo.Token);
            if (!respuesta.IsSuccessStatusCode)
                logger.LogWarning("No se publicó {Evento}: Usuarios respondió HTTP {Estado}.", evento, (int)respuesta.StatusCode);
        }
        catch (Exception ex)
        {
            // No registrar el texto de la notificación ni credenciales.
            logger.LogWarning("No se publicó {Evento}: {Error}.", evento, ex.GetType().Name);
        }
    }
}
'@
New-Target 'src/Services/Chatbot/Infrastructure/Clients/NotificacionesEventosHttpClient.cs' $new

$old = @'
using Application.Perfil;
'@
$new = @'
using Application.Perfil;
using Application.Notificaciones;
'@
Patch-Text 'src/Services/Chatbot/Infrastructure/DependencyInjection.cs' $old $new 1

$old = @'
        // Timeout corto: si Usuarios no responde pronto, el chat sigue sin el perfil.
'@
$new = @'
        services.AddHttpClient<IClienteNotificacionesEventos, NotificacionesEventosHttpClient>(client =>
        {
            client.BaseAddress = baseUri;
            client.Timeout = TimeSpan.FromSeconds(3);
        });

        // Timeout corto: si Usuarios no responde pronto, el chat sigue sin el perfil.
'@
Patch-Text 'src/Services/Chatbot/Infrastructure/DependencyInjection.cs' $old $new 1

$old = @'
using Application.Perfil;
'@
$new = @'
using Application.Perfil;
using Application.Notificaciones;
'@
Patch-Text 'src/Services/Chatbot/Application/Cvs/GeneracionCvService.cs' $old $new 1

$old = @'
    GeneracionesEnCurso enCurso)
'@
$new = @'
    GeneracionesEnCurso enCurso, IClienteNotificacionesEventos? notificaciones = null)
'@
Patch-Text 'src/Services/Chatbot/Application/Cvs/GeneracionCvService.cs' $old $new 1

$old = @'
            return creado.Exito
                ? new ResultadoGeneracion(creado.Cv)
'@
$new = @'
            if (creado.Cv is { } cvGuardado && notificaciones is not null)
            {
                try
                {
                    await notificaciones.PublicarAsync(usuarioId, "N12", cvGuardado.Id.ToString("D"),
                        $"Tu currículum {cvGuardado.Titulo} fue generado correctamente con inteligencia artificial.");
                }
                catch (Exception ex) { System.Diagnostics.Trace.TraceWarning("No se publicó N12: {0}.", ex.GetType().Name); }
            }
            return creado.Exito
                ? new ResultadoGeneracion(creado.Cv)
'@
Patch-Text 'src/Services/Chatbot/Application/Cvs/GeneracionCvService.cs' $old $new 1

$old = @'
    private const int MaxItemsLista = 20;
'@
$new = @'
    public bool PerfilLaboralModificado { get; private set; }

    private const int MaxItemsLista = 20;
'@
Patch-Text 'src/Services/Chatbot/Application/Perfil/HerramientasPerfil.cs' $old $new 1

$old = @'
        var resultado = await perfiles.GuardarPerfilLaboralAsync(accessToken, nuevo, ct);
'@
$new = @'
        var huboCambios = JsonSerializer.Serialize(laboral) != JsonSerializer.Serialize(nuevo);
        var resultado = await perfiles.GuardarPerfilLaboralAsync(accessToken, nuevo, ct);
        if (resultado.Exito && huboCambios) PerfilLaboralModificado = true;
'@
Patch-Text 'src/Services/Chatbot/Application/Perfil/HerramientasPerfil.cs' $old $new 1

$old = @'
public record EnviarMensajeResponse(MensajeResponse MensajeUsuario, MensajeResponse Respuesta);
'@
$new = @'
public record EnviarMensajeResponse(MensajeResponse MensajeUsuario, MensajeResponse Respuesta,
    bool PerfilLaboralModificado = false);
'@
Patch-Text 'src/Services/Chatbot/Application/Chats/ChatDtos.cs' $old $new 1

$old = @'
using Application.Perfil;
'@
$new = @'
using Application.Perfil;
using Application.Notificaciones;
'@
Patch-Text 'src/Services/Chatbot/Application/Chats/ChatService.cs' $old $new 1

$old = @'
OpcionesChat opciones, HerramientasEmpleos empleos)
'@
$new = @'
OpcionesChat opciones, HerramientasEmpleos empleos,
    IClienteNotificacionesEventos? notificaciones = null)
'@
Patch-Text 'src/Services/Chatbot/Application/Chats/ChatService.cs' $old $new 1

$old = @'
        IEjecutorHerramientas? herramientas = opciones.HerramientasPerfil && perfil is not null
            ? new HerramientasCombinadas(new HerramientasPerfil(perfiles, accessToken),
                new HerramientasCv(cvs, accessToken), empleos)
            : empleos;

        var textoRespuesta = await asistente.ResponderAsync(historial, contextoPerfil, herramientas, cancellationToken);
'@
$new = @'
        var herramientasPerfil = opciones.HerramientasPerfil && perfil is not null
            ? new HerramientasPerfil(perfiles, accessToken) : null;
        IEjecutorHerramientas? herramientas = herramientasPerfil is not null
            ? new HerramientasCombinadas(herramientasPerfil, new HerramientasCv(cvs, accessToken), empleos)
            : empleos;

        string textoRespuesta;
        try
        {
            textoRespuesta = await asistente.ResponderAsync(historial, contextoPerfil, herramientas, cancellationToken);
        }
        finally
        {
            // Una herramienta puede haber guardado el perfil aunque falle la respuesta final de IA.
            if (herramientasPerfil?.PerfilLaboralModificado == true && notificaciones is not null)
            {
                try
                {
                    await notificaciones.PublicarAsync(usuarioId, "N13", mensajeUsuario.Id.ToString("D"),
                        "El chatbot actualizó tu perfil laboral.", chatId);
                }
                catch (Exception ex) { System.Diagnostics.Trace.TraceWarning("No se publicó N13: {0}.", ex.GetType().Name); }
            }
        }
'@
Patch-Text 'src/Services/Chatbot/Application/Chats/ChatService.cs' $old $new 1

$old = @'
return new EnviarMensajeResponse(ToResponse(mensajeUsuario), ToResponse(respuesta));
'@
$new = @'
return new EnviarMensajeResponse(ToResponse(mensajeUsuario), ToResponse(respuesta),
            herramientasPerfil?.PerfilLaboralModificado == true);
'@
Patch-Text 'src/Services/Chatbot/Application/Chats/ChatService.cs' $old $new 1

}

$old = @'
    public string? Evento { get; set; }
'@
$new = @'
    public string? Evento { get; set; }
    public Guid? ReferenciaId { get; set; }
'@
Patch-Text 'src/Services/Usuarios/Domain/Entities/Notificacion.cs' $old $new 1

$old = @'
    string? Evento = null
'@
$new = @'
    string? Evento = null,
    Guid? ReferenciaId = null
'@
Patch-Text 'src/Services/Usuarios/Application/Notificaciones/Responses/NotificacionResponse.cs' $old $new 1

$old = @'
            n.Evento
'@
$new = @'
            n.Evento,
            n.ReferenciaId
'@
Patch-Text 'src/Services/Usuarios/Application/Notificaciones/NotificacionService.cs' $old $new 1

$old = @'
"N01" or "N02" or "N03" or "N04" or "N05" or "N06" or "N07" or "N08" or "N09" => TipoNotificacion.Postulacion,
'@
$new = @'
"N01" or "N02" or "N03" or "N04" or "N05" or "N06" or "N07" or "N08" or "N09" or "N14" => TipoNotificacion.Postulacion,
'@
Patch-Text 'src/Services/Usuarios/Application/Notificaciones/NotificacionService.cs' $old $new 1

$old = @'
        var id = new Guid(bytes.AsSpan(0, 16));
'@
$new = @'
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
'@
Patch-Text 'src/Services/Usuarios/Application/Notificaciones/NotificacionService.cs' $old $new 1

$old = @'
Tipo = tipo, Evento = evento, Mensaje = mensaje.Trim(), Leido = false, Fecha = DateTime.UtcNow
'@
$new = @'
Tipo = tipo, Evento = evento, ReferenciaId = referenciaId, Mensaje = mensaje.Trim(), Leido = false, Fecha = DateTime.UtcNow
'@
Patch-Text 'src/Services/Usuarios/Application/Notificaciones/NotificacionService.cs' $old $new 1

$old = @'
""Tipo"", ""Evento"", ""Mensaje""
'@
$new = @'
""Tipo"", ""Evento"", ""ReferenciaId"", ""Mensaje""
'@
Patch-Text 'src/Services/Usuarios/Infrastructure/Persistence/Repositories/NotificacionRepository.cs' $old $new 1

$old = @'
{notificacion.Tipo.ToString()}, {notificacion.Evento}, {notificacion.Mensaje}
'@
$new = @'
{notificacion.Tipo.ToString()}, {notificacion.Evento}, CAST({notificacion.ReferenciaId} AS uuid), {notificacion.Mensaje}
'@
Patch-Text 'src/Services/Usuarios/Infrastructure/Persistence/Repositories/NotificacionRepository.cs' $old $new 1

$old = @'
                ON CONFLICT (""Id"") DO NOTHING", cancellationToken);
'@
$new = @'
                ON CONFLICT (""Id"") DO UPDATE SET ""ReferenciaId"" = EXCLUDED.""ReferenciaId""
                WHERE notificaciones.""ReferenciaId"" IS NULL AND EXCLUDED.""ReferenciaId"" IS NOT NULL", cancellationToken);
'@
Patch-Text 'src/Services/Usuarios/Infrastructure/Persistence/Repositories/NotificacionRepository.cs' $old $new 1

$old = @'
or "N09" or "N10",
'@
$new = @'
or "N09" or "N10" or "N14",
'@
Patch-Text 'src/Services/Usuarios/Api/Controllers/NotificacionesController.cs' $old $new 1

$old = @'
                    b.Property<string>("Evento")
                        .HasMaxLength(3)
                        .HasColumnType("character varying(3)");
'@
$new = @'
                    b.Property<string>("Evento")
                        .HasMaxLength(3)
                        .HasColumnType("character varying(3)");

                    b.Property<Guid?>("ReferenciaId")
                        .HasColumnType("uuid");
'@
Patch-Text 'src/Services/Usuarios/Infrastructure/Migrations/AppDbContextModelSnapshot.cs' $old $new 1

$new = @'
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable
namespace Infrastructure.Migrations;

public partial class NotificacionesReferencias : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(name: "ReferenciaId", table: "notificaciones", type: "uuid", nullable: true);
    }
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(name: "ReferenciaId", table: "notificaciones");
    }
}
'@
New-Target 'src/Services/Usuarios/Infrastructure/Migrations/20261129220000_NotificacionesReferencias.cs' $new

$snapshot = Get-Target 'src/Services/Usuarios/Infrastructure/Migrations/AppDbContextModelSnapshot.cs'
$designer = $snapshot.Replace('using Microsoft.EntityFrameworkCore.Infrastructure;', "using Microsoft.EntityFrameworkCore.Infrastructure;`nusing Microsoft.EntityFrameworkCore.Migrations;")
$designer = $designer.Replace('partial class AppDbContextModelSnapshot : ModelSnapshot', "[Migration(`"20261129220000_NotificacionesReferencias`")]`n    partial class NotificacionesReferencias")
$designer = $designer.Replace('protected override void BuildModel(ModelBuilder modelBuilder)', 'protected override void BuildTargetModel(ModelBuilder modelBuilder)')
if (!$designer.Contains('[Migration("20261129220000_NotificacionesReferencias")]') -or !$designer.Contains('BuildTargetModel')) { throw 'No se pudo generar el designer.' }
New-Target 'src/Services/Usuarios/Infrastructure/Migrations/20261129220000_NotificacionesReferencias.Designer.cs' $designer

$old = @'
    public Task RecomendacionAsync(Guid usuarioId, Empleo oferta, decimal compatibilidad)
'@
$new = @'
    public Task CupoDiarioAsync(Guid usuarioId, DateTime inicioUtc, int limite)
    {
        var clave = inicioUtc.ToString("yyyy-MM-ddTHH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
        return PublicarSeguroAsync(usuarioId, "N14", clave,
            $"Alcanzaste el límite diario de {limite} postulaciones del agente. Las postulaciones automáticas se reanudarán cuando haya cupo disponible.");
    }

    public Task RecomendacionAsync(Guid usuarioId, Empleo oferta, decimal compatibilidad)
'@
Patch-Text 'src/Services/EmpleosYpostulaciones/Application/Postulaciones/NotificacionesPostulaciones.cs' $old $new 1

$old = @'
                await Informar(usuarioId, "CupoAgotado", "Se alcanzó el límite diario de postulaciones autónomas.", null, ct);
'@
$new = @'
                if (notificaciones is not null) await notificaciones.CupoDiarioAsync(usuarioId, inicio, config.LimiteDiario);
                await Informar(usuarioId, "CupoAgotado", "Se alcanzó el límite diario de postulaciones autónomas.", null, ct);
'@
Patch-Text 'src/Services/EmpleosYpostulaciones/Application/Postulaciones/ProcesamientoAutonomoService.cs' $old $new 1

$old = @'
            else if (!falloPreparacion)
                await Informar(usuarioId, "EvaluacionFinalizada", "La evaluación terminó. Se volverá a revisar en el próximo ciclo.", candidatos.Count, ct);
'@
$new = @'
            else if (!falloPreparacion)
                await Informar(usuarioId, "EvaluacionFinalizada", "La evaluación terminó. Se volverá a revisar en el próximo ciclo.", candidatos.Count, ct);
            // Verificar también al finalizar el ciclo, sin esperar la próxima evaluación.
            if (notificaciones is not null)
            {
                try
                {
                    var vigenteCupo = await consultas.ConfiguracionAsync(usuarioId, ct);
                    if (vigenteCupo is not null && Permitido(vigenteCupo.Modo) && vigenteCupo.LimiteDiario is >= 1 and <= 15)
                    {
                        var (desde, hasta) = DiaLocalUtc(DateTime.UtcNow, vigenteCupo.ZonaHoraria);
                        if (await registro.CupoConsumidoAsync(usuarioId, desde, hasta, ct) >= vigenteCupo.LimiteDiario)
                            await notificaciones.CupoDiarioAsync(usuarioId, desde, vigenteCupo.LimiteDiario);
                    }
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                { System.Diagnostics.Trace.TraceWarning("No se pudo verificar el cupo para notificaciones: {0}.", ex.GetType().Name); }
            }
'@
Patch-Text 'src/Services/EmpleosYpostulaciones/Application/Postulaciones/ProcesamientoAutonomoService.cs' $old $new 1

Write-Targets
