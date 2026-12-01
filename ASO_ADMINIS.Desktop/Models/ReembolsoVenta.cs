namespace ASO_ADMINIS.Desktop.Models;

public sealed class ReembolsoVenta : IEntidad<int>, IDeOrganizacion, IConVersion
{
    public int Id { get; set; }
    public int OrganizacionId { get; set; }
    public byte[]? Version { get; set; }
    public int FacturaId { get; set; }
    public int NotaCreditoId { get; set; }
    public DateTime Fecha { get; set; }
    public MonedaGasto Moneda { get; set; }
    public decimal Monto { get; set; }
    public decimal MontoBs { get; set; }
    public decimal? TasaBcv { get; set; }
    public int? CuentaId { get; set; }
    public int? TurnoId { get; set; }
    public string Referencia { get; set; } = string.Empty;
    public string Motivo { get; set; } = string.Empty;
    public int UsuarioId { get; set; }
    public DateTime FechaRegistro { get; set; }
    public DateTime? FechaAnulacion { get; set; }
    public int? AnuladoPorId { get; set; }
    public string MotivoAnulacion { get; set; } = string.Empty;
    public string Numero => $"REE-{Id:000000}";
}
