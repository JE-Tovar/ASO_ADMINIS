using ASO_ADMINIS.Desktop.Models;

namespace ASO_ADMINIS.Desktop.ViewModels;

public sealed class TipoVentaEditorViewModel : CrudEditorViewModelBase
{
    public override string Titulo => "Nueva venta";
    public override string TextoAccion => "Continuar";
    public TipoDocumentoVenta Tipo { get; set; } = TipoDocumentoVenta.Factura;

    protected override bool Validar(out string? error)
    {
        error = Tipo is TipoDocumentoVenta.Factura or TipoDocumentoVenta.OrdenEntrega
            ? null : "Elija Factura u Orden de entrega.";
        return error is null;
    }
}
