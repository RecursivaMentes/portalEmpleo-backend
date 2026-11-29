using System.Net;
using System.Net.Http.Json;
using Application.Postulaciones;
using Microsoft.Extensions.Configuration;

namespace EmpleosYpostulaciones.Infrastructure.Clients;

public sealed class ConsultasAutonomasHttpClient(IHttpClientFactory fabrica, IConfiguration opciones,
    IConfiguracionOperativaPostulaciones? configuracionLocal = null)
    : IConsultasProcesamientoInterno, IDatosExternosOrdenamientoInterno
{
    private sealed record CompatibilidadInterna(Guid EmpleoId, decimal Score);

    private static HttpRequestMessage CrearSolicitud(string ruta, IConfiguration opciones)
    {
        var clave = opciones["InternalServices:EmpleosYpostulaciones:Key"];
        if (string.IsNullOrWhiteSpace(clave))
            throw new InvalidOperationException("Falta la credencial interna de EmpleosYpostulaciones.");
        var request = new HttpRequestMessage(HttpMethod.Get, ruta);
        request.Headers.Add("X-Internal-Service", "EmpleosYpostulaciones");
        request.Headers.Add("X-Internal-Key", clave);
        return request;
    }

    private async Task<HttpResponseMessage> ConsultarAsync(string cliente, string ruta, CancellationToken ct)
    {
        using var solicitud = CrearSolicitud(ruta, opciones);
        var respuesta = await fabrica.CreateClient(cliente).SendAsync(solicitud, ct);
        if (respuesta.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            respuesta.Dispose();
            throw new HttpRequestException("Credencial interna rechazada.", null, respuesta.StatusCode);
        }
        return respuesta;
    }

    public async Task<List<Guid>> UsuariosLegadosHabilitadosAsync(CancellationToken ct = default)
    {
        using var respuesta = await ConsultarAsync("UsuariosOrdenPendientes", "/internal/usuarios/postulaciones/habilitadas", ct);
        respuesta.EnsureSuccessStatusCode();
        return await respuesta.Content.ReadFromJsonAsync<List<Guid>>(cancellationToken: ct)
            ?? throw new System.Text.Json.JsonException("Lista interna de usuarios vacía.");
    }

    public async Task<ConfiguracionProcesamiento?> ConfiguracionAsync(Guid usuarioId,
        CancellationToken ct = default)
    {
        using var respuesta = await ConsultarAsync("UsuariosOrdenPendientes",
            $"/internal/usuarios/{usuarioId}/postulaciones/configuracion", ct);
        if (respuesta.StatusCode == HttpStatusCode.NotFound) return null;
        respuesta.EnsureSuccessStatusCode();
        var legada = await respuesta.Content.ReadFromJsonAsync<ConfiguracionProcesamiento>(cancellationToken: ct)
            ?? throw new System.Text.Json.JsonException("Configuracion interna vacia.");
        return configuracionLocal is null ? legada
            : await configuracionLocal.InicializarOLeerAsync(usuarioId, legada, ct);
    }

    public async Task<ValidacionPerfilLaboralResultado?> ValidarPerfilAsync(Guid usuarioId,
        CancellationToken ct = default)
    {
        using var respuesta = await ConsultarAsync("UsuariosOrdenPendientes",
            $"/internal/usuarios/{usuarioId}/perfil-laboral/validacion", ct);
        if (respuesta.StatusCode == HttpStatusCode.NotFound) return null;
        respuesta.EnsureSuccessStatusCode();
        return await respuesta.Content.ReadFromJsonAsync<ValidacionPerfilLaboralResultado>(cancellationToken: ct)
            ?? throw new System.Text.Json.JsonException("Validacion interna vacia.");
    }

    public async Task<bool> ValidarCvAsync(Guid usuarioId, Guid cvId, CancellationToken ct = default)
    {
        using var respuesta = await ConsultarAsync("UsuariosOrdenPendientes",
            $"/internal/usuarios/{usuarioId}/cvs/{cvId}/validacion", ct);
        if (respuesta.StatusCode == HttpStatusCode.NotFound) return false;
        respuesta.EnsureSuccessStatusCode();
        return respuesta.StatusCode == HttpStatusCode.NoContent;
    }

    public Task<DatosExternosOrdenamiento> ObtenerInternoAsync(Guid usuarioId,
        CancellationToken ct = default) => ObtenerInternoAsync(usuarioId, null, ct);

    public Task<DatosExternosOrdenamiento> ObtenerInternoAsync(Guid usuarioId, int compatibilidadMinima,
        CancellationToken ct = default) => ObtenerInternoAsync(usuarioId, (int?)compatibilidadMinima, ct);

    public Task<DatosExternosOrdenamiento> ObtenerPuntajesPendientesAsync(Guid usuarioId, List<Guid> ids, CancellationToken ct = default) =>
        ObtenerInternoAsync(usuarioId, null, ct, ids);

    private async Task<DatosExternosOrdenamiento> ObtenerInternoAsync(Guid usuarioId, int? compatibilidadMinima,
        CancellationToken ct, List<Guid>? ids = null)
    {
        var configuracion = await ConfiguracionAsync(usuarioId, ct)
            ?? throw new InvalidOperationException("Cuenta no disponible para ordenamiento interno.");
        var ruta = $"/internal/recomendaciones/usuarios/{usuarioId}/analizar";
        if (compatibilidadMinima.HasValue)
            ruta += $"?compatibilidadMinima={compatibilidadMinima.Value}";
        using var solicitudPendientes = ids is null ? null : CrearSolicitud(
            $"/internal/recomendaciones/usuarios/{usuarioId}/analizar-pendientes", opciones);
        if (solicitudPendientes is not null)
        {
            solicitudPendientes.Method = HttpMethod.Post;
            solicitudPendientes.Content = JsonContent.Create(ids);
        }
        using var respuesta = solicitudPendientes is null
            ? await ConsultarAsync("RecomendacionesOrdenPendientes", ruta, ct)
            : await fabrica.CreateClient("RecomendacionesOrdenPendientes").SendAsync(solicitudPendientes, ct);
        // Un 404 no es una lista de recomendaciones vacia. Puede indicar que
        // el perfil interno o la ruta no estan disponibles.
        try { respuesta.EnsureSuccessStatusCode(); }
        catch (HttpRequestException ex)
        {
            throw new ServicioDependienteException("Recomendaciones",
                $"No fue posible consultar las compatibilidades (HTTP {(int)respuesta.StatusCode}).", ex);
        }
        var resultados = await respuesta.Content.ReadFromJsonAsync<List<CompatibilidadInterna>>(
            cancellationToken: ct) ?? throw new System.Text.Json.JsonException("Compatibilidades vacias.");
        var pref = configuracion.Preferencias;
        return new DatosExternosOrdenamiento(
            configuracion.OrdenPendientes ?? "Prioridad",
            pref is null ? null : new PreferenciasParaPrioridad(
                pref.PuestosInteres, pref.UbicacionesLaborales,
                pref.ModalidadesTrabajo, pref.TiposContrato, pref.ExpectativaSalarial),
            resultados.GroupBy(x => x.EmpleoId).ToDictionary(x => x.Key, x => x.First().Score));
    }
}
