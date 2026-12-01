namespace ASO_ADMINIS.Desktop.Models;

public sealed class ReglaDescuentoPago : IEntidad<int>, IDeOrganizacion
{
    public int Id { get; set; }
    public int OrganizacionId { get; set; }
    public MetodoPago Metodo { get; set; }
    public decimal Porcentaje { get; set; }
}
