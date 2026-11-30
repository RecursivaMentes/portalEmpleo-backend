using Microsoft.AspNetCore.Http;
using PortalEmpleo.Shared.Authentication;
using Xunit;

namespace Usuarios.Tests;
public sealed class SesionRefreshCsrfTests
{
    [Theory]
    [InlineData("https://otro.example", false)]
    [InlineData("http://localhost:5173", true)]
    public void RefreshSinJwt_ValidaOrigen(string origen, bool permitido)
    {
        var contexto = new DefaultHttpContext();
        contexto.Request.Method = "POST";
        contexto.Request.Path = "/api/auth/refresh";
        contexto.Request.Headers.Cookie = "RefreshToken=ejemplo";
        contexto.Request.Headers.Origin = origen;
        Assert.Equal(permitido, CookieCsrfProtection.IsAllowed(contexto.Request, "http://localhost:5173"));
    }
}
