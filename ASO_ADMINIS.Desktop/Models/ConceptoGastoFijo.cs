namespace ASO_ADMINIS.Desktop.Models;

public sealed class ConceptoGastoFijo : IEntidad<int>, IDeOrganizacion, IConVersion
{
    public int Id { get; set; }
    public int OrganizacionId { get; set; }
    public byte[]? Version { get; set; }
    public string Nombre { get; set; } = "";
    public string Categoria { get; set; } = "";
    public string Beneficiario { get; set; } = "";
    public bool Activo { get; set; } = true;

    public ConceptoGastoFijo Clonar() => (ConceptoGastoFijo)MemberwiseClone();
}
