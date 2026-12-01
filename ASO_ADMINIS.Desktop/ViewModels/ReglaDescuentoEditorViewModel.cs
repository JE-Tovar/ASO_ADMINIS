using ASO_ADMINIS.Desktop.Models;

namespace ASO_ADMINIS.Desktop.ViewModels;

public sealed class ReglaDescuentoEditorViewModel : CrudEditorViewModelBase
{
    private readonly IReadOnlyList<ReglaDescuentoPago> _reglas;
    private PagoVentaEditorViewModel.OpcionMetodoPago _metodo;
    private string _porcentaje = string.Empty;

    public ReglaDescuentoEditorViewModel(IReadOnlyList<ReglaDescuentoPago> reglas)
    {
        _reglas = reglas;
        _metodo = Metodos[0];
        CargarPorcentaje();
    }

    public override string Titulo => "Descuentos por medio de pago";
    public IReadOnlyList<PagoVentaEditorViewModel.OpcionMetodoPago> Metodos { get; } =
        PagoVentaEditorViewModel.Metodos.Where(m => m.Valor != MetodoPago.Cashea).ToArray();
    public PagoVentaEditorViewModel.OpcionMetodoPago Metodo
    {
        get => _metodo;
        set { if (value is not null && SetProperty(ref _metodo, value)) CargarPorcentaje(); }
    }
    public string Porcentaje
    {
        get => _porcentaje;
        set => SetProperty(ref _porcentaje, value);
    }
    public decimal PorcentajeValor => VentaEditorViewModel.LeerDescuento(Porcentaje);

    private void CargarPorcentaje() =>
        Porcentaje = (_reglas.FirstOrDefault(r => r.Metodo == Metodo.Valor)?.Porcentaje ?? 0m).ToString("0.##");

    protected override bool Validar(out string? error)
    {
        error = PorcentajeValor is < 0m or >= 100m || decimal.Round(PorcentajeValor, 2) != PorcentajeValor
            ? "Indique un porcentaje entre 0 y 99,99 con hasta dos decimales." : null;
        return error is null;
    }
}
