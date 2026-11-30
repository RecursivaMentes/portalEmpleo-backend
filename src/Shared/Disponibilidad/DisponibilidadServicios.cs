using System.Collections.Concurrent;
using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace PortalEmpleo.Shared.Disponibilidad;

public static class DisponibilidadServicios
{
    public static IServiceCollection AgregarDisponibilidad<T>(this IServiceCollection servicios) where T : DbContext
    {
        servicios.AgregarDisponibilidad();
        servicios.AddHealthChecks().AddCheck<ConexionBaseDatos<T>>("base_de_datos", tags: ["ready"], timeout: TimeSpan.FromSeconds(4));
        return servicios;
    }
    public static IServiceCollection AgregarDisponibilidad(this IServiceCollection servicios)
    {
        servicios.AddHealthChecks();
        servicios.AddTransient<ResilienciaHttp>();
        servicios.ConfigureHttpClientDefaults(cliente => cliente.AddHttpMessageHandler<ResilienciaHttp>());
        return servicios;
    }

    public static void MapearDisponibilidad(this IEndpointRouteBuilder rutas)
    {
        rutas.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();
        rutas.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = r => r.Tags.Contains("ready") }).AllowAnonymous();
    }
}

public sealed class ConexionBaseDatos<T>(IServiceScopeFactory fabrica) : IHealthCheck where T : DbContext
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        await using var scope = fabrica.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<T>();
        return await db.Database.CanConnectAsync(ct) ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy();
    }
}

// Un circuito por destino y proceso. Los clientes conservan sus timeouts originales.
// Solo GET/HEAD sin contenido se reintentan: ninguna escritura se reproduce.
public sealed class ResilienciaHttp : DelegatingHandler
{
    private sealed class Circuito
    {
        public int Fallos;
        public DateTime AbiertoHasta;
        public bool Probando;
        public readonly object Puerta = new();
    }
    private static readonly ConcurrentDictionary<string, Circuito> circuitos = new(StringComparer.OrdinalIgnoreCase);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (request.RequestUri is not { IsAbsoluteUri: true } uri) return await base.SendAsync(request, ct);
        var circuito = circuitos.GetOrAdd(uri.GetLeftPart(UriPartial.Authority), _ => new());
        bool prueba = false;
        lock (circuito.Puerta)
        {
            if (circuito.AbiertoHasta > DateTime.UtcNow || circuito.Probando)
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) { RequestMessage = request };
            if (circuito.AbiertoHasta != default) { circuito.Probando = true; prueba = true; }
        }
        bool lectura = !prueba && request.Content is null && (request.Method == HttpMethod.Get || request.Method == HttpMethod.Head);
        bool fallo = false;
        bool resultado = false;
        try
        {
            HttpResponseMessage? respuesta = null;
            try { respuesta = await base.SendAsync(request, ct); }
            catch (HttpRequestException) when (lectura && !ct.IsCancellationRequested) { }
            if (lectura && (respuesta is null || Transitorio(respuesta.StatusCode)))
            {
                respuesta?.Dispose();
                await Task.Delay(TimeSpan.FromMilliseconds(300), ct);
                using var copia = new HttpRequestMessage(request.Method, request.RequestUri) { Version = request.Version, VersionPolicy = request.VersionPolicy };
                foreach (var header in request.Headers) copia.Headers.TryAddWithoutValidation(header.Key, header.Value);
                foreach (var opcion in request.Options) copia.Options.Set(new HttpRequestOptionsKey<object?>(opcion.Key), opcion.Value);
                respuesta = await base.SendAsync(copia, ct);
                respuesta.RequestMessage = request;
            }
            if (respuesta is null) throw new HttpRequestException("Servicio no disponible.");
            fallo = Transitorio(respuesta.StatusCode);
            resultado = true;
            return respuesta;
        }
        catch (HttpRequestException) { fallo = true; resultado = true; throw; }
        finally
        {
            lock (circuito.Puerta)
            {
                if (resultado && fallo)
                {
                    if (++circuito.Fallos >= 3 || prueba) circuito.AbiertoHasta = DateTime.UtcNow.AddSeconds(20);
                }
                else if (resultado) { circuito.Fallos = 0; circuito.AbiertoHasta = default; }
                if (prueba) circuito.Probando = false;
            }
        }
    }
    private static bool Transitorio(HttpStatusCode estado) => estado is HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout;
}
