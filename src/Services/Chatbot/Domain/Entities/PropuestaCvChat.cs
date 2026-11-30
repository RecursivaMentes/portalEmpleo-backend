namespace Domain.Entities;

public sealed class PropuestaCvChat
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ChatId { get; set; }
    public Guid MensajeId { get; set; }
    public Guid CvId { get; set; }
    public string Titulo { get; set; } = "";
    public long VersionOriginal { get; set; }
    public string TextoOriginal { get; set; } = "";
    public string TextoPropuesto { get; set; } = "";
    public string Estado { get; set; } = "Pendiente";
    public DateTime FechaUtc { get; set; } = DateTime.UtcNow;
}
