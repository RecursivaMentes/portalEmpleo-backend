using System.Text.Json;
using Application.Cvs;
using Application.Herramientas;
using Xunit;

namespace Chatbot.Tests;
public sealed class PropuestasCvChatTests
{
    private sealed class Cliente : ICvUsuarioClient
    {
        public readonly Guid Id = Guid.NewGuid();
        public int Escrituras;
        private CvUsuario Cv => new(Id, "Mi CV", "# Nombre\nExperiencia", false, false, DateTime.UtcNow, DateTime.UtcNow, 3);
        public Task<ResultadoListarCvs> ListarAsync(string token, CancellationToken ct) => Task.FromResult(new ResultadoListarCvs([Cv]));
        public Task<ResultadoObtenerCv> ObtenerAsync(string token, Guid cvId, CancellationToken ct) => Task.FromResult(new ResultadoObtenerCv(Cv));
        public Task<ResultadoObtenerCv> ActualizarTextoAsync(string token, Guid id, string texto, long version, CancellationToken ct)
        { Escrituras++; return Task.FromResult(new ResultadoObtenerCv(Cv)); }
        public Task<ResultadoCrearCv> CrearAsync(string token, string titulo, string texto, bool principal, CancellationToken ct) => throw new NotSupportedException();
    }

    [Fact]
    public async Task HerramientasAcumulanCambiosSinEscribirElCv()
    {
        var cliente = new Cliente();
        var h = new HerramientasCv(cliente, "token");
        var resultado = await h.EjecutarAsync(new LlamadaHerramienta("reemplazar_texto_cv",
            JsonSerializer.Serialize(new { cv_id = cliente.Id, texto_actual = "Experiencia", texto_nuevo = "Experiencia laboral" })), default);
        Assert.False(resultado.EsError);
        resultado = await h.EjecutarAsync(new LlamadaHerramienta("agregar_texto_cv",
            JsonSerializer.Serialize(new { cv_id = cliente.Id, texto = "## Habilidades" })), default);
        Assert.False(resultado.EsError);
        var p = Assert.Single(h.Propuestas);
        Assert.Equal(3, p.VersionOriginal);
        Assert.Equal("# Nombre\nExperiencia", p.TextoOriginal);
        Assert.Equal("# Nombre\nExperiencia laboral\n## Habilidades", p.TextoPropuesto);
        Assert.Equal(0, cliente.Escrituras);
    }
}
