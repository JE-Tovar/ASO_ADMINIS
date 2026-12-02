namespace ASO_ADMINIS.Desktop.Models;

public enum TipoCargoCliente { Interes, Mora }

public sealed class CargoCliente : IEntidad<int>, IDeOrganizacion
{
    public int Id { get; set; }
    public int OrganizacionId { get; set; }
    public int CuentaPorCobrarId { get; set; }
    public TipoCargoCliente Tipo { get; set; }
    public DateTime Fecha { get; set; }
    public DateTime Vencimiento { get; set; }
    public decimal MontoBs { get; set; }
    public string Concepto { get; set; } = string.Empty;
    public string Referencia { get; set; } = string.Empty;
    public int? NotaDebitoId { get; set; }
    public int UsuarioId { get; set; }
    public DateTime FechaRegistro { get; set; }
    public DateTime? FechaReversion { get; set; }
    public int? UsuarioReversionId { get; set; }
    public string? MotivoReversion { get; set; }
    public string TipoTexto => Tipo == TipoCargoCliente.Mora ? "Recargo por mora" : "Interés";
}

public sealed class RetencionIslrRecibida : IEntidad<int>, IDeOrganizacion
{
    public int Id { get; set; }
    public int OrganizacionId { get; set; }
    public int ClienteId { get; set; }
    public string AgenteRif { get; set; } = string.Empty;
    public string Numero { get; set; } = string.Empty;
    public DateTime Fecha { get; set; }
    public decimal MontoBs { get; set; }
    public int UsuarioId { get; set; }
    public DateTime FechaRegistro { get; set; }
    public DateTime? FechaReversion { get; set; }
    public int? UsuarioReversionId { get; set; }
    public string? MotivoReversion { get; set; }
    public List<AplicacionRetencionIslr> Aplicaciones { get; set; } = [];
}

public sealed class AplicacionRetencionIslr
{
    public int CuentaPorCobrarId { get; set; }
    public decimal MontoBs { get; set; }
}
