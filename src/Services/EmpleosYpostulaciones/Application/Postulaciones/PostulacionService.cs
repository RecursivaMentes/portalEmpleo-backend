using Domain.Entities;
using Domain.Enums;

namespace Application.Postulaciones;

public class PostulacionService(IPostulacionRepository repository, ICvValidationClient cvValidation,
    IPerfilLaboralValidationClient perfilValidation, IConsultasProcesamientoInterno? validacionInterna = null,
    ICopiaHistoricaCv? copiaHistorica = null, NotificacionesPostulaciones? notificaciones = null)
{
    public async Task<Postulacion> CrearAsync(
        CrearPostulacionRequest request,
        string token,
        CancellationToken cancellationToken = default)
    {
        await ValidarInicioManualAsync(request.UsuarioId, request.EmpleoId, cancellationToken);
        var creada = await ValidarYConstruirAsync(request, token, cancellationToken);
        await repository.AgregarAsync(creada, cancellationToken);
        if (notificaciones is not null) await notificaciones.EnviadaAsync(creada, false);
        return creada;
    }

    public Task ValidarInicioManualAsync(Guid usuarioId, Guid empleoId, CancellationToken ct = default)
    {
        if (usuarioId == Guid.Empty || empleoId == Guid.Empty) throw PostulacionException.DatosInvalidos();
        return repository.ValidarInicioManualAsync(usuarioId, empleoId, ct);
    }

    // Misma regla de negocio para usuario autenticado e integracion interna.
    public Task<Postulacion> ValidarYConstruirAsync(
        CrearPostulacionRequest request, string token, CancellationToken cancellationToken = default) =>
        ValidarYConstruirComunAsync(request,
            ct => perfilValidation.ValidarAsync(token, ct),
            ct => cvValidation.PerteneceAlUsuarioAsync(request.CvId, token, ct), cancellationToken);

    public Task<Postulacion> ValidarYConstruirInternoAsync(
        CrearPostulacionRequest request, CancellationToken cancellationToken = default,
        long? versionCvEsperada = null)
    {
        if (validacionInterna is null) throw new InvalidOperationException("Falta validacion interna.");
        return ValidarYConstruirComunAsync(request,
            async ct => await validacionInterna.ValidarPerfilAsync(request.UsuarioId, ct)
                ?? throw PostulacionException.PerfilIncompleto(null),
            ct => validacionInterna.ValidarCvAsync(request.UsuarioId, request.CvId, ct),
            cancellationToken, versionCvEsperada);
    }

    private async Task<Postulacion> ValidarYConstruirComunAsync(
        CrearPostulacionRequest request,
        Func<CancellationToken, Task<ValidacionPerfilLaboralResultado>> validarPerfil,
        Func<CancellationToken, Task<bool>> validarCv,
        CancellationToken cancellationToken, long? versionCvEsperada = null)
    {
        if (request.UsuarioId == Guid.Empty ||
            request.EmpleoId == Guid.Empty ||
            request.CvId == Guid.Empty)
        {
            throw PostulacionException.DatosInvalidos();
        }

        if (request.TextoPresentacion is { Length: > 4000 })
            throw PostulacionException.PresentacionInvalida();

        var empleo = await repository.ObtenerEmpleoAsync(
            request.EmpleoId, cancellationToken);

        if (empleo is null)
            throw PostulacionException.OfertaNoEncontrada();

        if (empleo.Estado != EstadoEmpleo.Publicado)
            throw PostulacionException.OfertaNoDisponible();

        if (empleo.FechaCierre.HasValue &&
            empleo.FechaCierre.Value <= DateTime.UtcNow)
        {
            throw PostulacionException.OfertaFinalizada();
        }

        var validacionPerfil = await validarPerfil(cancellationToken);
        if (!validacionPerfil.PerfilCompleto)
            throw PostulacionException.PerfilIncompleto(validacionPerfil.Faltantes);
        if (!await validarCv(cancellationToken))
            throw PostulacionException.CvNoEncontrado();

        bool yaPostulado = await repository.ExistePostulacionAsync(
            request.UsuarioId,
            request.EmpleoId,
            cancellationToken);

        if (yaPostulado)
            throw PostulacionException.Duplicada();

        var postulacion = new Postulacion
        {
            Id = Guid.NewGuid(),
            UsuarioId = request.UsuarioId,
            EmpleoId = request.EmpleoId,
            CvId = request.CvId,
            TextoPresentacion = request.TextoPresentacion,
            Estado = EstadoPostulacion.Pendiente,
            FechaPostulacion = DateTime.UtcNow,
            HistorialEstadosJson = System.Text.Json.JsonSerializer.Serialize(new[]
            {
                new { estado = "Pendiente", fechaUtc = DateTime.UtcNow }
            })
        };

        // Se adjunta la copia vigente ANTES de insertar Postulacion. Ningun envio sin documento.
        // En tests antiguos el adaptador es opcional; en el host API se registra obligatoriamente.
        if (copiaHistorica is not null)
        {
            var documento = await copiaHistorica.ObtenerVersionAsync(request.UsuarioId, request.CvId,
                versionCvEsperada, cancellationToken);
            postulacion.CvDocumentoEnviado = documento.Contenido;
            postulacion.CvDocumentoMime = documento.Mime;
            postulacion.CvDocumentoNombre = documento.Nombre;
        }
        return postulacion;
    }
    
    public Task<bool> OcultarParaUsuarioAsync(Guid postulacionId, Guid usuarioId, CancellationToken ct = default) =>
        repository.OcultarParaUsuarioAsync(postulacionId, usuarioId, ct);

    public async Task<List<PostulacionResponse>> ObtenerPorUsuarioAsync(
        Guid usuarioId,
        CancellationToken cancellationToken = default)
    {
        if (usuarioId == Guid.Empty)
        {
            throw new ArgumentException(
                "El identificador del usuario es obligatorio.");
        }

        var postulaciones = await repository.ObtenerPorUsuarioAsync(
            usuarioId, cancellationToken);
        return postulaciones.Select(PostulacionResponse.DesdeEntidad).ToList();
    }

    public async Task<PostulacionResponse?> ObtenerPorIdAsync(
        Guid postulacionId,
        Guid usuarioId,
        CancellationToken cancellationToken = default)
    {
        if (postulacionId == Guid.Empty || usuarioId == Guid.Empty)
            throw new ArgumentException("Los identificadores de postulación y usuario son obligatorios.");

        var postulacion = await repository.ObtenerPorIdAsync(postulacionId, cancellationToken);
        if (postulacion is null || postulacion.UsuarioId != usuarioId)
            return null;

        return PostulacionResponse.DesdeEntidad(postulacion);
    }
}
