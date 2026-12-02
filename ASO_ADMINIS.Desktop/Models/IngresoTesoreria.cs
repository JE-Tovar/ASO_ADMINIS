namespace ASO_ADMINIS.Desktop.Models;

public enum TipoIngresoTesoreria
{
    Deposito,
    AbonoDirecto,
    LiquidacionPunto
}

public enum OrigenFondos
{
    EntregaTurno,
    PagoFactura,
    ReciboCliente
}

public sealed class EntregaEfectivo : IEntidad<int>, IDeOrganizacion
{
    public int Id { get; set; }
    public int OrganizacionId { get; set; }
    public int TurnoId { get; set; }
    public MonedaGasto Moneda { get; set; }
    public decimal MontoEntregado { get; set; }
    public decimal FondoRetenido { get; set; }
    public DateTime Fecha { get; set; }
    public int UsuarioId { get; set; }
}

public sealed class IngresoTesoreria : IEntidad<int>, IDeOrganizacion
{
    public int Id { get; set; }
    public int OrganizacionId { get; set; }
    public TipoIngresoTesoreria Tipo { get; set; }
    public decimal Comision { get; set; }
    public List<AplicacionIngresoTesoreria> Aplicaciones { get; set; } = [];
}

public sealed class AplicacionIngresoTesoreria
{
    public OrigenFondos Origen { get; set; }
    public int OrigenId { get; set; }
    public decimal Monto { get; set; }
}

public sealed class AsignacionTurnoPunto : IEntidad<int>, IDeOrganizacion
{
    public int Id { get; set; }
    public int OrganizacionId { get; set; }
    public OrigenFondos Origen { get; set; }
    public int OrigenId { get; set; }
    public int TurnoId { get; set; }
    public int UsuarioId { get; set; }
    public DateTime Fecha { get; set; }
}
