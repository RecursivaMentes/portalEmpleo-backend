using System.Collections.Concurrent;

namespace Application.Postulaciones;

public sealed record EvaluacionAgente(string Estado, string Mensaje, DateTime FechaUtc, int? Candidatos = null);

// Estado de la última evaluación de cada cuenta en este proceso. No es historial persistente.
public sealed class DiagnosticoAgentePostulaciones
{
    private readonly ConcurrentDictionary<Guid, EvaluacionAgente> evaluaciones = new();
    private long proximoCicloTicks;
    private readonly object puertaAdelanto = new();
    private TaskCompletionSource<Guid>? solicitudAdelanto;
    private readonly ConcurrentDictionary<Guid, DateTime> siguientePorAdelanto = new();

    public bool AdelantoDisponible
    {
        get { lock (puertaAdelanto) return solicitudAdelanto is { Task.IsCompleted: false } && ProximoCicloUtc > DateTime.UtcNow; }
    }

    public bool SolicitarAdelanto(Guid usuarioId)
    {
        lock (puertaAdelanto)
            return usuarioId != Guid.Empty && ProximoCicloUtc > DateTime.UtcNow &&
                solicitudAdelanto?.TrySetResult(usuarioId) == true;
    }

    public void RegistrarAdelanto(Guid usuarioId, DateTime siguienteUtc)
    {
        siguientePorAdelanto[usuarioId] = siguienteUtc;
        Cambio?.Invoke(usuarioId);
    }

    public bool PuedeEvaluar(Guid usuarioId)
    {
        if (!siguientePorAdelanto.TryGetValue(usuarioId, out var siguiente)) return true;
        if (siguiente > DateTime.UtcNow) return false;
        siguientePorAdelanto.TryRemove(usuarioId, out _);
        return true;
    }

    public DateTime? ProximoCicloPara(Guid usuarioId)
    {
        var general = ProximoCicloUtc;
        return general.HasValue && siguientePorAdelanto.TryGetValue(usuarioId, out var siguiente) && siguiente > general.Value
            ? siguiente : general;
    }

    // Una única solicitud durante cada espera. El mismo trabajador ejecuta el motor.
    public async Task<Guid?> EsperarAdelantoAsync(DateTime fechaUtc, CancellationToken ct)
    {
        var espera = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (puertaAdelanto)
        {
            solicitudAdelanto = espera;
            ProgramarProximoCiclo(fechaUtc);
        }
        try
        {
            var restante = fechaUtc - DateTime.UtcNow;
            if (restante > TimeSpan.Zero) await espera.Task.WaitAsync(restante, ct);
        }
        catch (TimeoutException) { }
        finally
        {
            lock (puertaAdelanto)
            {
                solicitudAdelanto = null;
                ProgramarProximoCiclo(null);
            }
        }
        return espera.Task.IsCompletedSuccessfully ? espera.Task.Result : null;
    }
    public DateTime? ProximoCicloUtc
    {
        get
        {
            var ticks = Interlocked.Read(ref proximoCicloTicks);
            return ticks == 0 ? null : new DateTime(ticks, DateTimeKind.Utc);
        }
    }
    public event Action<Guid?>? Cambio;
    public void ProgramarProximoCiclo(DateTime? fechaUtc)
    {
        var nuevo = fechaUtc?.Ticks ?? 0;
        if (Interlocked.Exchange(ref proximoCicloTicks, nuevo) != nuevo) Cambio?.Invoke(null);
    }
    public EvaluacionAgente? Obtener(Guid usuarioId) => evaluaciones.GetValueOrDefault(usuarioId);
    public void Registrar(Guid usuarioId, string estado, string mensaje, int? candidatos = null)
    {
        evaluaciones[usuarioId] = new(estado, mensaje, DateTime.UtcNow, candidatos);
        Cambio?.Invoke(usuarioId);
    }
}
