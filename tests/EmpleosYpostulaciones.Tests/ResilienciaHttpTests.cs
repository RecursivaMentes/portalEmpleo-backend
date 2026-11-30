using System.Net;
using PortalEmpleo.Shared.Disponibilidad;
using Xunit;

namespace EmpleosYpostulaciones.Tests;

public sealed class ResilienciaHttpTests
{
    [Fact]
    public async Task Get_RecuperaFalloTransitorioUnaVez()
    {
        var destino = new Respuestas(HttpStatusCode.ServiceUnavailable, HttpStatusCode.OK);
        using var http = Crear(destino);
        using var respuesta = await http.GetAsync("/consulta");
        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        Assert.Equal(2, destino.Cantidad);
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    [InlineData("PATCH")]
    [InlineData("DELETE")]
    public async Task Escrituras_NoSeReintentan(string metodo)
    {
        var destino = new Respuestas(HttpStatusCode.ServiceUnavailable, HttpStatusCode.OK);
        using var http = Crear(destino);
        using var solicitud = new HttpRequestMessage(new HttpMethod(metodo), "/escritura");
        using var respuesta = await http.SendAsync(solicitud);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, respuesta.StatusCode);
        Assert.Equal(1, destino.Cantidad);
    }

    [Fact]
    public async Task Autorizacion_NoActivaReintento()
    {
        var destino = new Respuestas(HttpStatusCode.Unauthorized);
        using var http = Crear(destino);
        using var respuesta = await http.GetAsync("/consulta");
        Assert.Equal(HttpStatusCode.Unauthorized, respuesta.StatusCode);
        Assert.Equal(1, destino.Cantidad);
    }

    [Fact]
    public async Task Circuito_AbreDespuesDeTresFallos()
    {
        var destino = new Respuestas(HttpStatusCode.ServiceUnavailable);
        using var http = Crear(destino);
        for (int i = 0; i < 3; i++)
        {
            using var solicitud = new HttpRequestMessage(HttpMethod.Post, "/escritura");
            using var respuesta = await http.SendAsync(solicitud);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, respuesta.StatusCode);
        }
        using var cuarta = await http.GetAsync("/consulta");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, cuarta.StatusCode);
        Assert.Equal(3, destino.Cantidad);
    }

    private static HttpClient Crear(HttpMessageHandler destino) => new(new ResilienciaHttp { InnerHandler = destino })
    { BaseAddress = new Uri($"https://{Guid.NewGuid():N}.example.test/") };

    private sealed class Respuestas(params HttpStatusCode[] estados) : HttpMessageHandler
    {
        public int Cantidad { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(new HttpResponseMessage(estados[Math.Min(Cantidad++, estados.Length - 1)]));
        }
    }
}
