namespace Application.Postulaciones;

/// <summary>Errores de negocio de las postulaciones. La conversion a HTTP corresponde a Api.</summary>
public sealed class PostulacionException : Exception
{
    public string CodigoError { get; }

    private PostulacionException(string codigoError, string mensaje, Exception? innerException = null)
        : base(mensaje, innerException)
    {
        CodigoError = codigoError;
    }

    public static PostulacionException DatosInvalidos() =>
        new("DATOS_INVALIDOS", "Faltan datos obligatorios para completar la solicitud.");

    public static PostulacionException PresentacionInvalida() =>
        new("PRESENTACION_INVALIDA", "La presentación no puede superar los 4000 caracteres.");

    public static PostulacionException OfertaNoEncontrada() =>
        new("OFERTA_NO_ENCONTRADA", "La oferta laboral no existe.");

    public static PostulacionException OfertaNoDisponible() =>
        new("OFERTA_NO_DISPONIBLE", "La oferta laboral no está publicada.");

    public static PostulacionException OfertaFinalizada() =>
        new("OFERTA_FINALIZADA", "El plazo de postulación de esta oferta finalizó.");

    public static PostulacionException PerfilIncompleto(IReadOnlyList<string>? faltantes) =>
        new("PERFIL_INCOMPLETO", faltantes is { Count: > 0 }
            ? $"Tu perfil laboral está incompleto. Faltan: {string.Join(", ", faltantes)}."
            : "Tu perfil laboral está incompleto. Completá los datos obligatorios.");

    public static PostulacionException CvNoEncontrado() =>
        new("CV_NO_ENCONTRADO", "El CV no existe o no pertenece al usuario.");

    public static PostulacionException Duplicada(Exception? innerException = null) =>
        new("POSTULACION_DUPLICADA", "Ya te postulaste a esta oferta laboral.", innerException);

    public static PostulacionException PendienteDuplicado() =>
        new("PENDIENTE_DUPLICADO", "La oferta ya se encuentra en pendientes.");

    public static PostulacionException TrabajoIaActivo() =>
        new("TRABAJO_IA_ACTIVO", "Hay una preparación de IA en curso o pendiente de revisión para esta oferta. Detenela o cancelala antes de quitar la oferta.");

    public static PostulacionException OfertaDescartada() =>
        new("OFERTA_DESCARTADA", "Marcaste esta oferta como no interesante para el agente. No se enviará automáticamente.");

    public static PostulacionException PendienteRetirado() =>
        new("PENDIENTE_RETIRADO", "Esta oferta ya no está en tus pendientes. No se enviará automáticamente.");

    public static PostulacionException PreparacionEnCursoOferta() =>
        new("PREPARACION_EN_CURSO_OFERTA", "Ya existe una preparación de IA para esta oferta. Revisala o cancelala antes de postularte manualmente.");

    public static PostulacionException EliminarPostulacionActiva() =>
        new("ELIMINAR_POSTULACION_ACTIVA", "Retirá la postulación antes de eliminarla.");

    public static PostulacionException PreparacionDuplicada() =>
        new("PREPARACION_DUPLICADA", "Ya existe una preparacion pendiente para esta oferta.");

    public static PostulacionException CambioNoAutorizado() =>
        new("CAMBIO_NO_AUTORIZADO", "No pudimos confirmar este cambio. Actualizá la información y volvé a intentarlo.");

    public static PostulacionException CambioUsuarioEnCurso() =>
        new("CAMBIO_USUARIO_EN_CURSO", "Hay un cambio de tu perfil en curso. Volvé a intentarlo en unos instantes.");

    public static PostulacionException IaOcupada() =>
        new("IA_OCUPADA", "La IA esta trabajando en otra postulacion.");

    public static PostulacionException PreparacionNoCancelable() =>
        new("PREPARACION_NO_CANCELABLE", "La preparacion no puede cancelarse en este estado.");

    public static PostulacionException PreparacionNoEditable() =>
        new("PREPARACION_NO_EDITABLE", "La preparacion no esta pendiente de aprobacion.");
    public static PostulacionException PreparacionDesactualizada() =>
        new("PREPARACION_DESACTUALIZADA", "La preparacion cambio de estado; actualiza antes de enviar.");
    public static PostulacionException CambiosSinAceptar() =>
        new("CAMBIOS_SIN_ACEPTAR", "Hay cambios propuestos pendientes de aceptar o descartar.");
    public static PostulacionException SinCambios() =>
        new("SIN_CAMBIOS", "No hay cambios nuevos para revisar o aceptar.");
    public static PostulacionException SesionNoValida() =>
        new("SESION_NO_VALIDA", "La sesion no permite validar los datos externos.");
    public static PostulacionException OrdenamientoNoDisponible(Exception? ex = null) =>
        new("ORDENAMIENTO_NO_DISPONIBLE", "No se pudo consultar el ordenamiento de postulaciones.", ex);
    public static PostulacionException OfertaEnEspera() =>
        new("OFERTA_EN_ESPERA", "Esta oferta tiene una espera temporal antes de volver a seleccionarse automáticamente.");

    public static PostulacionException LimiteDiarioAlcanzado() =>
        new("LIMITE_DIARIO_ALCANZADO", "Se alcanzó el límite diario de preparaciones o envíos autónomos.");
    public static PostulacionException EstadoInvalido() =>
        new("TRANSICION_ESTADO_INVALIDA", "El cambio de estado solicitado no está permitido.");
    public static PostulacionException DatosExternosInvalidos() =>
        new("DATOS_EXTERNOS_INVALIDOS", "El servicio consultado devolvio datos invalidos.");
}
