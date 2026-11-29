using Domain.Entities;

namespace Application.Postulaciones;

public sealed record PreferenciasProcesamiento(
    List<string>? PuestosInteres, List<string>? UbicacionesLaborales,
    List<string>? ModalidadesTrabajo, List<string>? TiposContrato,
    decimal? ExpectativaSalarial, List<string>? Exclusiones);

public sealed record ConfiguracionProcesamiento(
    string? Modo, int CompatibilidadMinima, int LimiteDiario,
    PreferenciasProcesamiento? Preferencias, string? OrdenPendientes, string? ZonaHoraria = null);

public interface IConfiguracionOperativaPostulaciones
{
    Task<ConfiguracionProcesamiento> InicializarOLeerAsync(Guid usuarioId,
        ConfiguracionProcesamiento legada, CancellationToken ct = default);
    Task GuardarAsync(Guid usuarioId, ConfiguracionProcesamiento nueva,
        Guid operacionId, CancellationToken ct = default);
    Task<InicioCambioUsuario> IniciarCambioAsync(Guid usuarioId, CancellationToken ct = default);
    Task FinalizarCambioAsync(Guid usuarioId, Guid operacionId, CancellationToken ct = default);
}

public sealed record InicioCambioUsuario(bool Permitido, Guid? OperacionId,
    Guid? PreparacionId, int? VersionEdicion, string? Estado);

public interface IConsultasProcesamientoInterno
{
    Task<List<Guid>> UsuariosLegadosHabilitadosAsync(CancellationToken ct = default) => Task.FromResult(new List<Guid>());
    Task<ConfiguracionProcesamiento?> ConfiguracionAsync(Guid usuarioId, CancellationToken ct = default);
    Task<ValidacionPerfilLaboralResultado?> ValidarPerfilAsync(Guid usuarioId, CancellationToken ct = default);
    Task<bool> ValidarCvAsync(Guid usuarioId, Guid cvId, CancellationToken ct = default);
}

public interface IDatosExternosOrdenamientoInterno
{
    Task<DatosExternosOrdenamiento> ObtenerInternoAsync(Guid usuarioId, CancellationToken ct = default);
    async Task<DatosExternosOrdenamiento> ObtenerPuntajesPendientesAsync(Guid usuarioId, List<Guid> ids, CancellationToken ct = default)
    {
        var datos = await ObtenerInternoAsync(usuarioId, ct);
        return datos with { Compatibilidades = datos.Compatibilidades.Where(x => ids.Contains(x.Key)).ToDictionary(x => x.Key, x => x.Value) };
    }
    async Task<DatosExternosOrdenamiento> ObtenerInternoAsync(Guid usuarioId, int compatibilidadMinima,
        CancellationToken ct = default)
    {
        var datos = await ObtenerInternoAsync(usuarioId, ct);
        return datos with { Compatibilidades = datos.Compatibilidades
            .Where(x => x.Value >= compatibilidadMinima && x.Value <= 100m)
            .ToDictionary(x => x.Key, x => x.Value) };
    }
}

// El Commit 9 conectara Chatbot a este contrato. Una implementacion no configurada
// NO debe iniciar preparaciones ni enviar postulaciones de prueba.
public sealed record ResultadoPreparacionIA(Guid? CvId, string? TextoPresentacion,
    bool RequiereAprobacionCv, string? CvTextoPropuesto = null,
    string? CvTituloPropuesto = null, long? CvVersionOriginal = null, bool CrearCvNuevo = false);
public interface IPreparadorPostulacionesIA
{
    bool Disponible { get; }
    Task<ResultadoPreparacionIA> PrepararAsync(Guid usuarioId, Guid empleoId, CancellationToken ct = default);
    Task<ResultadoPreparacionIA> ModificarAsync(Guid usuarioId, Guid empleoId,
        string instrucciones, Guid? cvAnterior, string? textoAnterior, CancellationToken ct = default) =>
        throw new NotSupportedException("Este preparador no admite cambios solicitados por el usuario.");
}

public sealed record IntentoProcesamientoAutonomo(
    Guid UsuarioId, Guid EmpleoId, Guid? PreparacionId,
    string Resultado, string? Motivo, DateTime FechaUtc);

public sealed record CupoDiarioAgente(int Consumidas, int Limite);

public interface IRegistroProcesamientoAutonomo
{
    Task<CupoDiarioAgente?> ObtenerCupoDiarioAsync(Guid usuarioId, CancellationToken ct = default) =>
        Task.FromResult<CupoDiarioAgente?>(null);
    Task<List<Guid>> UsuariosConPendientesAsync(CancellationToken ct = default);
    Task<List<Guid>> UsuariosHabilitadosAsync(CancellationToken ct = default) =>
        UsuariosConPendientesAsync(ct);
    Task<List<Guid>> UsuariosSinConfiguracionAsync(List<Guid> ids, CancellationToken ct = default) => Task.FromResult(ids);
    // Implementación predeterminada para no romper los adaptadores existentes.
    Task RegistrarFalloUsuarioAsync(Guid usuarioId, Exception error, CancellationToken ct = default) => Task.CompletedTask;
    Task RegistrarCantidadUsuariosAsync(int cantidad, CancellationToken ct = default) => Task.CompletedTask;
    Task<string?> ModoOperativoAsync(Guid usuarioId, CancellationToken ct = default) => Task.FromResult<string?>(null);
    Task RegistrarEvaluacionAsync(Guid usuarioId, string estado, int? candidatos = null, CancellationToken ct = default) => Task.CompletedTask;
    Task<int> CupoConsumidoAsync(Guid usuarioId, DateTime inicioUtc, DateTime finUtc, CancellationToken ct = default);
    Task<int> IntentosEnPeriodoAsync(Guid usuarioId, Guid empleoId, DateTime desdeUtc, CancellationToken ct = default);
    Task<Empleo?> ObtenerOfertaAsync(Guid empleoId, CancellationToken ct = default);
    Task<PreparacionPostulacion?> EstadoActualAsync(Guid preparacionId, Guid usuarioId, CancellationToken ct = default);
    Task GuardarPreparacionAsync(PreparacionPostulacion preparacion, CancellationToken ct = default);
    Task RegistrarIntentoAsync(IntentoProcesamientoAutonomo intento, CancellationToken ct = default);
    Task<int> RecuperarInterrumpidasAsync(DateTime limiteUtc, CancellationToken ct = default);
    async Task<bool> GuardarPropuestaConCupoAsync(PreparacionPostulacion preparacion, int limite,
        DateTime inicioUtc, DateTime finUtc, CancellationToken ct = default)
    {
        await GuardarPreparacionAsync(preparacion, ct);
        return await ReservarCupoPropuestaAsync(preparacion.Id, preparacion.UsuarioId, limite, inicioUtc, finUtc, ct);
    }
    Task<bool> ReservarCupoPropuestaAsync(Guid preparacionId, Guid usuarioId, int limite,
        DateTime inicioUtc, DateTime finUtc, CancellationToken ct = default) =>
        throw new NotSupportedException("El registro no implementa reserva de cupo.");
    Task<List<PreparacionPostulacion>> ObtenerCvEnAplicacionAsync(DateTime limiteUtc, CancellationToken ct = default);
}
