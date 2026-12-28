namespace ASO_ADMINIS.Desktop.Models;

public enum CondicionIva
{
    PorConfirmar,
    Ordinario,
    Formal,
    NoSujeto
}

public enum MedioFiscal
{
    SinConfirmar,
    MaquinaFiscal,
    ImprentaDigital,
    PortalSeniat,
    Talonario
}

public sealed record DatosImprentaFiscal(string RazonSocial, string Rif, string Providencia,
    DateTime? FechaAutorizacion, string RangoControl, DateTime? FechaAsignacionControl);

public sealed record FichaEmisionFiscal(string RazonSocial, string Rif, string Direccion, CondicionIva CondicionIva,
    string Leyenda, MedioFiscal Medio, string Canal, string Providencia, DatosImprentaFiscal? Imprenta = null,
    MedioFiscal MedioPrincipal = MedioFiscal.SinConfirmar);

public sealed record ReferenciaFiscal(string Control, string Serial, decimal Monto, MedioFiscal Medio, string Canal);

public sealed class OriginalFiscal : IDeOrganizacion
{
    public int OrganizacionId { get; set; }
    public int VentaId { get; set; }
    public string Extension { get; set; } = string.Empty;
    public byte[] Contenido { get; set; } = [];
    public DateTime ArchivadoEl { get; set; }
}
