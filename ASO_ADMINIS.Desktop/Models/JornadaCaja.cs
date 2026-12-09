namespace ASO_ADMINIS.Desktop.Models;

public enum EstadoJornadaCaja
{
    Abierta,
    ZPendiente,
    ZPorVerificar,
    Cerrada
}

public sealed class JornadaCaja : IEntidad<int>, IDeOrganizacion
{
    public int Id { get; set; }
    public int OrganizacionId { get; set; }
    public int CajaId { get; set; }
    public DateTime Dia { get; set; }
    public EstadoJornadaCaja Estado { get; set; }
    public bool RequiereZ { get; set; }
    public Guid? IntentoZ { get; set; }
    public DateTime? IntentadoEl { get; set; }
    public string SerialEmisor { get; set; } = string.Empty;
    public int? CierreZId { get; set; }
    public DateTime? CerradaEl { get; set; }
    public int? CerradaPorId { get; set; }
    public int? RevisadaPorId { get; set; }
    public DateTime? RevisadaEl { get; set; }
    public string MotivoRevision { get; set; } = string.Empty;
}
