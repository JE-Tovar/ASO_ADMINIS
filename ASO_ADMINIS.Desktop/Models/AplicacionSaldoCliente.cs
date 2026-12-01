namespace ASO_ADMINIS.Desktop.Models;

public sealed class AplicacionSaldoCliente : IEntidad<int>, IDeOrganizacion, IConVersion
{
    public int Id { get; set; }
    public int OrganizacionId { get; set; }
    public byte[]? Version { get; set; }
    public int CuentaOrigenId { get; set; }
    public int CuentaDestinoId { get; set; }
    public int ClienteId { get; set; }
    public decimal MontoBs { get; set; }
    public DateTime Fecha { get; set; }
    public int UsuarioId { get; set; }
    public DateTime? FechaReversion { get; set; }
    public string MotivoReversion { get; set; } = string.Empty;
    public int? UsuarioReversionId { get; set; }
    public string Numero => $"SC-{Id:000000}";
}
