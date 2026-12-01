namespace ASO_ADMINIS.Desktop.Models;

public sealed class AbonoProveedor : IEntidad<int>, IDeOrganizacion, IConVersion
{
    public int Id { get; set; }
    public int OrganizacionId { get; set; }
    public byte[]? Version { get; set; }
    public int FacturaProveedorId { get; set; }
    public int CuentaId { get; set; }
    public string CuentaNombre { get; set; } = "";
    public DateTime Fecha { get; set; }
    public string Referencia { get; set; } = "";
    public MonedaGasto MonedaPago { get; set; }
    public MonedaGasto MonedaDeuda { get; set; }
    public decimal MontoPago { get; set; }
    public decimal MontoAplicado { get; set; }
    public decimal MontoBs { get; set; }
    public decimal? TasaBcv { get; set; }
    public int UsuarioId { get; set; }
    public DateTime FechaRegistro { get; set; }
    public DateTime? FechaAnulacion { get; set; }
    public string MotivoAnulacion { get; set; } = "";
    public int? UsuarioAnulacionId { get; set; }

    public bool Vigente => FechaAnulacion is null;
    public string Numero => $"ABP-{Id:000000}";
    public string PagoTexto => $"{GastoVario.TextoDe(MonedaPago)} {MontoPago:N2}";
    public string AplicadoTexto => $"{GastoVario.TextoDe(MonedaDeuda)} {MontoAplicado:N2}";
    public string EstadoTexto => Vigente ? "Vigente" : "Anulado";
}
