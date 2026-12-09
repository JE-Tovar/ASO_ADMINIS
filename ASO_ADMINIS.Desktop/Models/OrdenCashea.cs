namespace ASO_ADMINIS.Desktop.Models;

public enum EstadoOrdenCashea
{
    InicialConfirmada,
    EmisionPorRevisar,
    FacturaPorVincular,
    Vinculada
}

public sealed class OrdenCashea : IEntidad<int>, IDeOrganizacion
{
    public int Id { get; set; }
    public int OrganizacionId { get; set; }
    public string Numero { get; set; } = string.Empty;
    public EstadoOrdenCashea Estado { get; set; }
    public Guid? IntentoEmision { get; set; }
    public string BorradorJson { get; set; } = string.Empty;
    public decimal InicialBs { get; set; }
    public decimal FinanciadoBs { get; set; }
    public string Cliente { get; set; } = string.Empty;
    public string Caja { get; set; } = string.Empty;
    public int? CajaId { get; set; }
    public int? TurnoId { get; set; }
    public int ConfirmadaPorId { get; set; }
    public DateTime ConfirmadaEl { get; set; }
    public int? FacturaId { get; set; }
    public string NumeroFiscal { get; set; } = string.Empty;
    public int? VinculadaPorId { get; set; }
    public DateTime? VinculadaEl { get; set; }
    public int? RevisadaPorId { get; set; }
    public DateTime? RevisadaEl { get; set; }

    public string EstadoTexto => Estado switch
    {
        EstadoOrdenCashea.InicialConfirmada => "Inicial confirmada",
        EstadoOrdenCashea.EmisionPorRevisar => "Emisión por revisar",
        EstadoOrdenCashea.FacturaPorVincular => "Factura por vincular",
        _ => "Vinculada"
    };
}
