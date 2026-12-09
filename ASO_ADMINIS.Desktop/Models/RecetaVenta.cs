namespace ASO_ADMINIS.Desktop.Models;

public sealed class RecetaVenta : IEntidad<int>, IDeOrganizacion, IConVersion
{
    public int Id { get; set; }
    public int OrganizacionId { get; set; }
    public byte[]? Version { get; set; }
    public string Nombre { get; set; } = string.Empty;
    public bool Activa { get; set; } = true;
    public int ServicioId { get; set; }
    public List<MaterialRecetaVenta> Materiales { get; set; } = [];
    public string EstadoTexto => Activa ? "Activa" : "Inactiva";
}

public sealed class MaterialRecetaVenta
{
    public int ArticuloId { get; set; }
    public decimal Cantidad { get; set; }
}
