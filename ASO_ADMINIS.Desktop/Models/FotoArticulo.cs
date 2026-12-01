namespace ASO_ADMINIS.Desktop.Models;

public sealed class FotoArticulo : IDeOrganizacion
{
    public int ArticuloId { get; set; }
    public int OrganizacionId { get; set; }
    public byte[] Datos { get; set; } = [];
}
