using Domain.Entities;
using Domain.Enums;

namespace Application.Postulaciones;

public sealed record OfertaPendienteDatos(
    Guid UsuarioId, Guid EmpleoId, DateTime FechaAgregado,
    string Titulo, DateTime? FechaCierre, string? Ubicacion,
    ModalidadTrabajo Modalidad, TipoContrato TipoContrato, decimal? SalarioMin,
    EstadoEmpleo Estado = EstadoEmpleo.Publicado, int? PosicionManual = null);

public sealed record PreferenciasParaPrioridad(
    List<string>? PuestosInteres,
    List<string>? UbicacionesLaborales,
    List<string>? ModalidadesTrabajo,
    List<string>? TiposContrato,
    decimal? ExpectativaSalarial);

public sealed record DatosExternosOrdenamiento(
    string OrdenPendientes,
    PreferenciasParaPrioridad? Preferencias,
    IReadOnlyDictionary<Guid, decimal> Compatibilidades);

public sealed record PendienteOrdenadoResponse(
    Guid UsuarioId, Guid EmpleoId, DateTime FechaAgregado,
    string Titulo, DateTime? FechaCierre,
    int Prioridad, decimal? Compatibilidad)
{
    public bool Disponible { get; init; } = true;
    public string? MotivoNoDisponible { get; init; }
    public bool OrdenManualActivo { get; init; }
    public int? PosicionManual { get; init; }
    public DateTime? ReintentarDesdeUtc { get; init; }
    public Guid? PreparacionId { get; init; }
    public string? EstadoPreparacion { get; init; }
}

public sealed record CandidatoPostulacionIA(Guid EmpleoId, decimal Compatibilidad, string FuenteOferta);

public interface IOrdenamientoPendientesRepository
{
    Task<List<OfertaPendienteDatos>> ObtenerPendientesAsync(Guid usuarioId, CancellationToken ct = default);
}

public interface IDatosExternosOrdenamiento
{
    Task<DatosExternosOrdenamiento> ObtenerAsync(Guid usuarioId, string accessToken, CancellationToken ct = default);
}

public sealed class OrdenamientoPendientesService(
    IOrdenamientoPendientesRepository pendientes,
    IDatosExternosOrdenamiento externos,
    IDatosExternosOrdenamientoInterno? internos = null,
    IPendientesYPreparacionesRepository? preparaciones = null)
{
    public async Task<List<PendienteOrdenadoResponse>> ListarAsync(
        Guid usuarioId, string accessToken, CancellationToken ct = default)
    {
        if (usuarioId == Guid.Empty || string.IsNullOrWhiteSpace(accessToken))
            throw PostulacionException.DatosInvalidos();
        var ofertas = await pendientes.ObtenerPendientesAsync(usuarioId, ct);
        if (ofertas.Count == 0) return [];
        var datos = await externos.ObtenerAsync(usuarioId, accessToken, ct);
        return await AdjuntarEstadoAsync(usuarioId, Ordenar(ofertas, datos, DateTime.UtcNow), ct);
    }

    public async Task<List<PendienteOrdenadoResponse>> ListarInternoAsync(
        Guid usuarioId, CancellationToken ct = default)
    {
        if (internos is null) throw new InvalidOperationException("Ordenamiento interno no configurado.");
        var ofertas = await pendientes.ObtenerPendientesAsync(usuarioId, ct);
        if (ofertas.Count == 0) return [];
        return await AdjuntarEstadoAsync(usuarioId,
            Ordenar(ofertas, await internos.ObtenerInternoAsync(usuarioId, ct), DateTime.UtcNow), ct);
    }

    public async Task<List<CandidatoPostulacionIA>> ListarCandidatosInternosAsync(Guid usuarioId,
        int compatibilidadMinima, CancellationToken ct = default, string? fuente = null, ConfiguracionProcesamiento? configuracion = null)
    {
        if (internos is null) throw new InvalidOperationException("Ordenamiento interno no configurado.");
        if (compatibilidadMinima is < 0 or > 100) throw PostulacionException.DatosInvalidos();
        var guardadas = await pendientes.ObtenerPendientesAsync(usuarioId, ct);
        if (fuente == PreparacionPostulacion.FuentePendientes && guardadas.Count == 0) return [];
        // Los puntajes de pendientes se usan para ordenar, nunca para aplicar un mínimo.
        var datos = fuente == PreparacionPostulacion.FuentePendientes && configuracion?.OrdenPendientes == "Manual"
            ? new DatosExternosOrdenamiento("Manual", null, new Dictionary<Guid, decimal>())
            : fuente == PreparacionPostulacion.FuentePendientes
                ? await internos.ObtenerPuntajesPendientesAsync(usuarioId, guardadas.Select(x => x.EmpleoId).Distinct().ToList(), ct)
            : fuente == PreparacionPostulacion.FuenteRecomendaciones
                ? await internos.ObtenerInternoAsync(usuarioId, Math.Max(10, compatibilidadMinima), ct)
                : await internos.ObtenerInternoAsync(usuarioId, ct);
        var descartadas = preparaciones is null ? new HashSet<Guid>() :
            (await preparaciones.ListarDescartadasAsync(usuarioId, ct)).ToHashSet();
        if (preparaciones is not null)
            descartadas.UnionWith((await preparaciones.ListarOfertasEnEsperaAsync(usuarioId, ct)).Keys);
        return SeleccionarCandidatos(guardadas, datos, descartadas, compatibilidadMinima, DateTime.UtcNow)
            .Where(x => fuente is null || x.FuenteOferta == fuente).ToList();
    }

    // La revalidación de pendientes no depende de Recomendaciones ni de su puntaje.
    public async Task<bool> SigueSeleccionableAsync(Guid usuarioId, Guid empleoId, string? fuente,
        int minimo, CancellationToken ct = default)
    {
        if (preparaciones is not null && (await preparaciones.ListarDescartadasAsync(usuarioId, ct)).Contains(empleoId))
            return false;
        if (fuente != PreparacionPostulacion.FuenteRecomendaciones)
            return (await pendientes.ObtenerPendientesAsync(usuarioId, ct)).Any(x => x.EmpleoId == empleoId &&
                x.Estado == EstadoEmpleo.Publicado && (!x.FechaCierre.HasValue || x.FechaCierre > DateTime.UtcNow));
        if (internos is null) throw new InvalidOperationException("Ordenamiento interno no configurado.");
        var datos = await internos.ObtenerInternoAsync(usuarioId, Math.Max(10, minimo), ct);
        return datos.Compatibilidades.TryGetValue(empleoId, out var score) && score >= Math.Max(10, minimo) && score <= 100m;
    }

    public static List<CandidatoPostulacionIA> SeleccionarCandidatos(
        IReadOnlyList<OfertaPendienteDatos> guardadas, DatosExternosOrdenamiento datos,
        IReadOnlySet<Guid> descartadas, int compatibilidadMinima, DateTime ahora)
    {
        var idsGuardadas = guardadas.Select(x => x.EmpleoId).ToHashSet();
        bool ScoreValido(Guid id) => datos.Compatibilidades.TryGetValue(id, out var score) &&
            score >= Math.Max(10, compatibilidadMinima) && score <= 100m && !descartadas.Contains(id);
        var candidatos = Ordenar(guardadas, datos, ahora)
            .Where(x => x.Disponible && !descartadas.Contains(x.EmpleoId))
            .Select(x => new CandidatoPostulacionIA(x.EmpleoId, x.Compatibilidad ?? 0m,
                PreparacionPostulacion.FuentePendientes)).ToList();
        candidatos.AddRange(datos.Compatibilidades.Where(x => !idsGuardadas.Contains(x.Key) && ScoreValido(x.Key))
            .OrderByDescending(x => x.Value)
            .Select(x => new CandidatoPostulacionIA(x.Key, x.Value, PreparacionPostulacion.FuenteRecomendaciones)));
        return candidatos;
    }

    private async Task<List<PendienteOrdenadoResponse>> AdjuntarEstadoAsync(
        Guid usuarioId, List<PendienteOrdenadoResponse> ofertas, CancellationToken ct)
    {
        if (preparaciones is null) return ofertas;
        var trabajos = (await preparaciones.ListarPreparacionesAsync(usuarioId, ct))
            .Where(x => x.Estado != EstadoPreparacionPostulacion.Cancelada &&
                        x.Estado != EstadoPreparacionPostulacion.Fallida &&
                        x.Estado != EstadoPreparacionPostulacion.Enviada)
            .GroupBy(x => x.EmpleoId).ToDictionary(g => g.Key,
                g => g.OrderByDescending(x => x.FechaCreacion).First());
        var esperas = await preparaciones.ListarOfertasEnEsperaAsync(usuarioId, ct);
        return ofertas.Select(o =>
        {
            var conEspera = o with { ReintentarDesdeUtc = esperas.TryGetValue(o.EmpleoId, out var fecha) ? fecha : null };
            return trabajos.TryGetValue(o.EmpleoId, out var t)
                ? conEspera with { PreparacionId = t.Id, EstadoPreparacion = t.Estado.ToString() } : conEspera;
        }).ToList();
    }

    // Un mismo orden para mostrar la lista y para elegir la siguiente oferta a procesar.
    public static List<PendienteOrdenadoResponse> Ordenar(
        IReadOnlyList<OfertaPendienteDatos> ofertas, DatosExternosOrdenamiento datos, DateTime ahora)
    {
        var resultados = ofertas.Select(oferta =>
        {
            var compatibilidad = datos.Compatibilidades.TryGetValue(oferta.EmpleoId, out var score)
                ? Math.Clamp(score, 0m, 100m) : (decimal?)null;
            var preferencias = PuntuarPreferencias(oferta, datos.Preferencias);
            var prioridad = CalcularPrioridad(compatibilidad, oferta.FechaCierre, preferencias,
                oferta.FechaAgregado, ahora);
            var motivo = oferta.Estado != EstadoEmpleo.Publicado
                ? "La oferta ya no está publicada."
                : oferta.FechaCierre is { } cierre && cierre <= ahora
                    ? "La oferta venció y ya no acepta postulaciones." : null;
            return new PendienteOrdenadoResponse(
                oferta.UsuarioId, oferta.EmpleoId, oferta.FechaAgregado,
                oferta.Titulo, oferta.FechaCierre, prioridad, compatibilidad)
            {
                OrdenManualActivo = datos.OrdenPendientes == "Manual",
                PosicionManual = oferta.PosicionManual,
                Disponible = motivo is null,
                MotivoNoDisponible = motivo
            };
        }).ToList();

        // Desempates entre criterios funcionales; sin usar el Id como prioridad.
        var orden = datos.OrdenPendientes;
        IOrderedEnumerable<PendienteOrdenadoResponse> ordenados = orden switch
        {
            "Manual" => resultados.OrderBy(x => x.PosicionManual ?? int.MaxValue)
                .ThenBy(x => x.FechaAgregado).ThenBy(x => x.EmpleoId),
            "Compatibilidad" => resultados
                .OrderByDescending(x => x.Compatibilidad ?? -1m)
                .ThenByDescending(x => x.Prioridad)
                .ThenBy(x => x.FechaCierre ?? DateTime.MaxValue)
                .ThenBy(x => x.FechaAgregado),
            "FechaCierre" => resultados
                .OrderBy(x => x.FechaCierre.HasValue ? 0 : 1)
                .ThenBy(x => x.FechaCierre ?? DateTime.MaxValue)
                .ThenByDescending(x => x.Prioridad)
                .ThenByDescending(x => x.Compatibilidad ?? -1m)
                .ThenBy(x => x.FechaAgregado),
            "Antiguos" => resultados
                .OrderBy(x => x.FechaAgregado)
                .ThenByDescending(x => x.Prioridad)
                .ThenByDescending(x => x.Compatibilidad ?? -1m)
                .ThenBy(x => x.FechaCierre ?? DateTime.MaxValue),
            "Recientes" => resultados
                .OrderByDescending(x => x.FechaAgregado)
                .ThenByDescending(x => x.Prioridad)
                .ThenByDescending(x => x.Compatibilidad ?? -1m)
                .ThenBy(x => x.FechaCierre ?? DateTime.MaxValue),
            _ => resultados
                .OrderByDescending(x => x.Prioridad)
                .ThenByDescending(x => x.Compatibilidad ?? -1m)
                .ThenBy(x => x.FechaCierre ?? DateTime.MaxValue)
                .ThenBy(x => x.FechaAgregado)
        };
        return ordenados.ThenBy(x => x.Titulo, StringComparer.OrdinalIgnoreCase).ToList();
    }

    // Los factores que carecen de datos no reciben puntajes inventados:
    // los pesos disponibles se normalizan para totalizar 100 %.
    public static int CalcularPrioridad(decimal? compatibilidad, DateTime? cierre,
        decimal? preferencias, DateTime fechaAgregado, DateTime ahora)
    {
        decimal puntos = 0m;
        decimal pesos = 0m;
        if (compatibilidad.HasValue)
        {
            puntos += Math.Clamp(compatibilidad.Value, 0m, 100m) * 55m;
            pesos += 55m;
        }
        if (cierre.HasValue)
        {
            var diasRestantes = (decimal)(cierre.Value - ahora).TotalDays;
            // Mayor urgencia cuanto menor sea el tiempo restante (horizonte de 30 dias).
            var urgencia = 100m * (1m - Math.Clamp(diasRestantes / 30m, 0m, 1m));
            puntos += urgencia * 25m;
            pesos += 25m;
        }
        if (preferencias.HasValue)
        {
            puntos += Math.Clamp(preferencias.Value, 0m, 100m) * 15m;
            pesos += 15m;
        }
        // Antiguedad: alcanza el maximo a los 30 dias; nunca negativa.
        var antiguedad = 100m * Math.Clamp((decimal)(ahora - fechaAgregado).TotalDays / 30m, 0m, 1m);
        puntos += antiguedad * 5m;
        pesos += 5m;
        return pesos == 0m ? 0 : (int)Math.Round(puntos / pesos, 0, MidpointRounding.AwayFromZero);
    }

    private static decimal? PuntuarPreferencias(OfertaPendienteDatos oferta, PreferenciasParaPrioridad? pref)
    {
        if (pref is null) return null;
        var total = 0;
        var coincidencias = 0;
        if (pref.PuestosInteres is { Count: > 0 })
        {
            total++;
            if (pref.PuestosInteres.Any(x => !string.IsNullOrWhiteSpace(x) &&
                oferta.Titulo.Contains(x, StringComparison.OrdinalIgnoreCase))) coincidencias++;
        }
        if (pref.UbicacionesLaborales is { Count: > 0 })
        {
            total++;
            if (pref.UbicacionesLaborales.Any(x => !string.IsNullOrWhiteSpace(x) &&
                oferta.Ubicacion?.Contains(x, StringComparison.OrdinalIgnoreCase) == true)) coincidencias++;
        }
        if (pref.ModalidadesTrabajo is { Count: > 0 })
        {
            total++;
            if (pref.ModalidadesTrabajo.Any(x =>
                string.Equals(x?.Trim(), oferta.Modalidad.ToString(), StringComparison.OrdinalIgnoreCase))) coincidencias++;
        }
        if (pref.TiposContrato is { Count: > 0 })
        {
            total++;
            if (pref.TiposContrato.Any(x =>
                string.Equals(x?.Trim(), oferta.TipoContrato.ToString(), StringComparison.OrdinalIgnoreCase))) coincidencias++;
        }
        if (pref.ExpectativaSalarial.HasValue && oferta.SalarioMin.HasValue)
        {
            total++;
            if (oferta.SalarioMin.Value >= pref.ExpectativaSalarial.Value) coincidencias++;
        }
        return total == 0 ? null : 100m * coincidencias / total;
    }
}
