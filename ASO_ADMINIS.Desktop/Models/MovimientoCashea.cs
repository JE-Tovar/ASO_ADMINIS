namespace ASO_ADMINIS.Desktop.Models;

public sealed class MovimientoCashea : IEntidad<int>, IDeOrganizacion
{
    public int Id { get; set; }
    public int OrganizacionId { get; set; }
    public int FacturaId { get; set; }
    public int? NotaCreditoId { get; set; }
    public DateTime Fecha { get; set; }
    public string Referencia { get; set; } = string.Empty;
    public decimal MontoBs { get; set; }
    public decimal ComisionBs { get; set; }
    public decimal ReducePendienteBs { get; set; }
    public int? CuentaId { get; set; }
    public int UsuarioId { get; set; }
    public DateTime FechaRegistro { get; set; }

    public string TipoTexto => NotaCreditoId.HasValue ? "Ajuste confirmado" : "Liquidación";
    public decimal NetoBancoBs => NotaCreditoId.HasValue ? 0m : MontoBs - ComisionBs;
    public decimal CompensadoBs => NotaCreditoId.HasValue ? MontoBs - ReducePendienteBs : 0m;
}
