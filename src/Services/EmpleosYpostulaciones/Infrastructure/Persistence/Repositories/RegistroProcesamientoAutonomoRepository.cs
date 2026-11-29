using Application.Postulaciones;
using Domain.Entities;
using Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace EmpleosYpostulaciones.Infrastructure.Persistence.Repositories;

public sealed class RegistroProcesamientoAutonomoRepository(AppDbContext db,
    ILogger<RegistroProcesamientoAutonomoRepository>? logger = null) : IRegistroProcesamientoAutonomo
{
    public Task RegistrarFalloUsuarioAsync(Guid usuarioId, Exception error, CancellationToken ct = default)
    {
        logger?.LogError(error, "Error procesando el usuario {UsuarioId}; el ciclo continúa.", usuarioId);
        return Task.CompletedTask;
    }

    public Task RegistrarCantidadUsuariosAsync(int cantidad, CancellationToken ct = default)
    {
        logger?.LogInformation("Cuentas candidatas al ciclo autónomo: {Cantidad}", cantidad);
        return Task.CompletedTask;
    }

    public async Task<CupoDiarioAgente?> ObtenerCupoDiarioAsync(Guid usuarioId, CancellationToken ct = default)
    {
        var config = await db.ConfiguracionesOperativas.AsNoTracking()
            .FirstOrDefaultAsync(c => c.UsuarioId == usuarioId, ct);
        if (config is null) return null;
        var (inicio, fin) = ProcesamientoAutonomoService.DiaLocalUtc(DateTime.UtcNow, config.ZonaHoraria);
        return new CupoDiarioAgente(await CupoConsumidoAsync(usuarioId, inicio, fin, ct), config.LimiteDiario);
    }

    public Task<string?> ModoOperativoAsync(Guid usuarioId, CancellationToken ct = default) =>
        db.ConfiguracionesOperativas.AsNoTracking().Where(c => c.UsuarioId == usuarioId)
            .Select(c => c.Modo).FirstOrDefaultAsync(ct);

    public Task RegistrarEvaluacionAsync(Guid usuarioId, string estado, int? candidatos = null, CancellationToken ct = default)
    {
        logger?.LogInformation("Agente usuario {UsuarioId}: {Estado}. Candidatos: {Candidatos}", usuarioId, estado, candidatos);
        return Task.CompletedTask;
    }

    public Task<List<Guid>> UsuariosConPendientesAsync(CancellationToken ct = default) =>
        db.EmpleosPendientes.AsNoTracking().Select(x => x.UsuarioId).Distinct().ToListAsync(ct);

    public Task<List<Guid>> UsuariosHabilitadosAsync(CancellationToken ct = default) =>
        db.ConfiguracionesOperativas.AsNoTracking()
            .Where(x => x.Modo == "Automatica" || x.Modo == "Asistida")
            .Select(x => x.UsuarioId)
            // Conserva la inicialización gradual de configuraciones anteriores.
            .Union(db.EmpleosPendientes.AsNoTracking()
                .Where(p => !db.ConfiguracionesOperativas.Any(c => c.UsuarioId == p.UsuarioId))
                .Select(p => p.UsuarioId))
            .OrderBy(x => x).ToListAsync(ct);

    public async Task<List<Guid>> UsuariosSinConfiguracionAsync(List<Guid> ids, CancellationToken ct = default)
    {
        if (ids.Count == 0) return [];
        var existentes = await db.ConfiguracionesOperativas.AsNoTracking().Where(x => ids.Contains(x.UsuarioId))
            .Select(x => x.UsuarioId).ToListAsync(ct);
        return ids.Except(existentes).ToList();
    }

    public Task<int> CupoConsumidoAsync(Guid usuarioId, DateTime inicioUtc, DateTime finUtc,
        CancellationToken ct = default) =>
        db.PreparacionesPostulacion.AsNoTracking().CountAsync(x =>
            x.UsuarioId == usuarioId && x.Origen == OrigenPreparacionPostulacion.IniciativaIA &&
            x.ContabilizadaEnCupo && x.Estado != EstadoPreparacionPostulacion.Cancelada &&
            x.Estado != EstadoPreparacionPostulacion.CancelacionSolicitada &&
            x.Estado != EstadoPreparacionPostulacion.Fallida && x.FechaContabilizacionUtc >= inicioUtc &&
            x.FechaContabilizacionUtc < finUtc, ct);

    public async Task<bool> GuardarPropuestaConCupoAsync(PreparacionPostulacion preparacion, int limite,
        DateTime inicioUtc, DateTime finUtc, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await BloqueoCupoPostulacion.TomarAsync(db, preparacion.UsuarioId, ct);
        var vigente = await db.ConfiguracionesOperativas.AsNoTracking().FirstOrDefaultAsync(x => x.UsuarioId == preparacion.UsuarioId, ct);
        if (vigente is not null)
        {
            limite = vigente.LimiteDiario;
            (inicioUtc, finUtc) = ProcesamientoAutonomoService.DiaLocalUtc(DateTime.UtcNow, vigente.ZonaHoraria);
        }
        var permitido = preparacion.ContabilizadaEnCupo || (vigente is not null && limite is >= 1 and <= 15 &&
            await CupoConsumidoAsync(preparacion.UsuarioId, inicioUtc, finUtc, ct) < limite);
        if (permitido && !preparacion.ContabilizadaEnCupo)
        {
            preparacion.ContabilizadaEnCupo = true;
            preparacion.FechaContabilizacionUtc = DateTime.UtcNow;
        }
        if (!permitido)
        {
            preparacion.Estado = EstadoPreparacionPostulacion.Fallida;
            preparacion.UltimoError = "Límite diario alcanzado durante la preparación.";
        }
        await GuardarPreparacionAsync(preparacion, ct);
        await tx.CommitAsync(ct);
        return permitido;
    }

    public async Task<bool> ReservarCupoPropuestaAsync(Guid preparacionId, Guid usuarioId,
        int limite, DateTime inicioUtc, DateTime finUtc, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await BloqueoCupoPostulacion.TomarAsync(db, usuarioId, ct);
        var prep = await db.PreparacionesPostulacion.FirstOrDefaultAsync(x =>
            x.Id == preparacionId && x.UsuarioId == usuarioId, ct);
        if (prep is null || prep.Estado is not (EstadoPreparacionPostulacion.PendienteAprobacion or EstadoPreparacionPostulacion.PendienteAprobacionCv))
            return false;
        if (prep.ContabilizadaEnCupo) return true;
        var cantidad = await db.PreparacionesPostulacion.AsNoTracking().CountAsync(x =>
            x.UsuarioId == usuarioId && x.Origen == OrigenPreparacionPostulacion.IniciativaIA &&
            x.ContabilizadaEnCupo && x.Estado != EstadoPreparacionPostulacion.Cancelada &&
            x.Estado != EstadoPreparacionPostulacion.CancelacionSolicitada &&
            x.Estado != EstadoPreparacionPostulacion.Fallida && x.FechaContabilizacionUtc >= inicioUtc &&
            x.FechaContabilizacionUtc < finUtc, ct);
        if (limite is < 1 or > 15 || cantidad >= limite) return false;
        prep.ContabilizadaEnCupo = true;
        prep.FechaContabilizacionUtc = DateTime.UtcNow;
        prep.VersionEdicion++;
        prep.FechaActualizacion = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }

    public Task<int> IntentosEnPeriodoAsync(Guid usuarioId, Guid empleoId, DateTime desdeUtc,
        CancellationToken ct = default) =>
        db.IntentosPostulacionIA.AsNoTracking().CountAsync(x =>
            x.UsuarioId == usuarioId && x.EmpleoId == empleoId && x.FechaUtc >= desdeUtc &&
            x.Resultado == "Fallida", ct);

    public Task<Empleo?> ObtenerOfertaAsync(Guid empleoId, CancellationToken ct = default) =>
        db.Empleos.AsNoTracking().FirstOrDefaultAsync(x => x.Id == empleoId, ct);

    public async Task<PreparacionPostulacion?> EstadoActualAsync(Guid preparacionId, Guid usuarioId,
        CancellationToken ct = default)
    {
        var seguimiento = db.ChangeTracker.Entries<PreparacionPostulacion>()
            .FirstOrDefault(x => x.Entity.Id == preparacionId);
        if (seguimiento is not null) seguimiento.State = EntityState.Detached;
        return await db.PreparacionesPostulacion.FirstOrDefaultAsync(x =>
            x.Id == preparacionId && x.UsuarioId == usuarioId, ct);
    }

    public async Task GuardarPreparacionAsync(PreparacionPostulacion preparacion, CancellationToken ct = default)
    {
        foreach (var entrada in db.ChangeTracker.Entries<PreparacionPostulacion>()
            .Where(e => e.State == EntityState.Modified))
        {
            var version = entrada.Property(x => x.VersionEdicion);
            if (version.CurrentValue == version.OriginalValue) version.CurrentValue++;
        }
        await db.SaveChangesAsync(ct);
    }

    public async Task RegistrarIntentoAsync(IntentoProcesamientoAutonomo intento,
        CancellationToken ct = default)
    {
        db.IntentosPostulacionIA.Add(new IntentoPostulacionIA
        {
            Id = Guid.NewGuid(), UsuarioId = intento.UsuarioId, EmpleoId = intento.EmpleoId,
            PreparacionId = intento.PreparacionId, Resultado = intento.Resultado,
            Motivo = intento.Motivo is { Length: > 500 } ? intento.Motivo[..500] : intento.Motivo,
            FechaUtc = intento.FechaUtc
        });
        await db.SaveChangesAsync(ct);
    }

    public Task<List<PreparacionPostulacion>> ObtenerCvEnAplicacionAsync(DateTime limiteUtc, CancellationToken ct = default) =>
        db.PreparacionesPostulacion.AsNoTracking()
            .Where(x => x.Estado == EstadoPreparacionPostulacion.AplicandoCv && x.FechaActualizacion < limiteUtc)
            .ToListAsync(ct);

    public async Task<int> RecuperarInterrumpidasAsync(DateTime limiteUtc, CancellationToken ct = default)
    {
        // Solo recupera tareas que ya no recibieron actividad durante el plazo establecido.
        var canceladas = await db.PreparacionesPostulacion
            .Where(x => x.Estado == EstadoPreparacionPostulacion.CancelacionSolicitada &&
                x.FechaActualizacion < limiteUtc)
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.Estado,
                EstadoPreparacionPostulacion.Cancelada).SetProperty(y => y.VersionEdicion, y => y.VersionEdicion + 1)
                .SetProperty(y => y.FechaActualizacion,
                DateTime.UtcNow), ct);
        var fallidas = await db.PreparacionesPostulacion
            .Where(x => (x.Estado == EstadoPreparacionPostulacion.Preparando ||
                         x.Estado == EstadoPreparacionPostulacion.EnModificacion) &&
                         x.FechaActualizacion < limiteUtc)
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.Estado,
                EstadoPreparacionPostulacion.Fallida).SetProperty(y => y.UltimoError,
                "Ejecucion interrumpida sin confirmacion").SetProperty(y => y.VersionEdicion, y => y.VersionEdicion + 1)
                .SetProperty(y => y.FechaActualizacion,
                DateTime.UtcNow), ct);
        var envios = await db.PreparacionesPostulacion
            .Where(x => x.Estado == EstadoPreparacionPostulacion.Enviando && x.FechaActualizacion < limiteUtc && x.PostulacionId == null)
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.Estado, EstadoPreparacionPostulacion.PendienteAprobacion)
                .SetProperty(y => y.UltimoError, "Envío interrumpido: revisá la preparación antes de confirmar.")
                .SetProperty(y => y.VersionEdicion, y => y.VersionEdicion + 1)
                .SetProperty(y => y.FechaActualizacion, DateTime.UtcNow), ct);
        return canceladas + fallidas + envios;
    }
}
