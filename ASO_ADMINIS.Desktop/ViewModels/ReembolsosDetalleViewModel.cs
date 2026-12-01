using System.Windows.Input;
using ASO_ADMINIS.Desktop.Models;
using ASO_ADMINIS.Desktop.Services;

namespace ASO_ADMINIS.Desktop.ViewModels;

public sealed class ReembolsosDetalleViewModel : DetalleViewModelBase<Venta>
{
    private readonly OperacionesVentaService _servicio;
    private readonly IServicioDialogo _dialogos;
    private ReembolsoVenta? _seleccionado;

    public ReembolsosDetalleViewModel(Venta nota, OperacionesVentaService servicio, IServicioDialogo dialogos)
        : base(nota)
    {
        _servicio = servicio;
        _dialogos = dialogos;
        RegistrarCommand = new RelayCommand(Registrar, () => Disponible > 0m && _servicio.PuedeReembolsar);
        AnularCommand = new RelayCommand(Anular, () => Seleccionado is { FechaAnulacion: null } && _servicio.PuedeAnular);
        Recargar();
    }

    public override string Titulo => $"Reembolsos · {Documento.NumeroFiscal}";
    public override double AnchoEditor => Ancho.Amplio;
    public ICommand RegistrarCommand { get; }
    public ICommand AnularCommand { get; }
    public IReadOnlyList<ReembolsoVenta> Items { get; private set; } = [];
    public decimal Disponible { get; private set; }
    public string DisponibleTexto => $"Disponible para reembolsar: Bs. {Disponible:N2}";
    public ReembolsoVenta? Seleccionado
    {
        get => _seleccionado;
        set { if (SetProperty(ref _seleccionado, value)) CommandManager.InvalidateRequerySuggested(); }
    }

    private void Recargar()
    {
        Items = _servicio.Reembolsos(Documento.Id);
        Disponible = _servicio.DisponibleReembolso(Documento.Id);
        OnPropertyChanged(nameof(Items));
        OnPropertyChanged(nameof(DisponibleTexto));
        CommandManager.InvalidateRequerySuggested();
    }

    private void Registrar()
    {
        var editor = new OperacionVentaEditorViewModel(OperacionVenta.Reembolso, Documento.NumeroFiscal,
            Disponible, _servicio.CuentasActivas());
        if (_dialogos.MostrarEditor(editor))
            Aplicar(() => _servicio.RegistrarReembolso(Documento.Id, editor.Fecha, editor.Moneda.Valor,
                editor.MontoValor, editor.Cuenta?.CuentaId, editor.Referencia, editor.Motivo));
    }

    private void Anular()
    {
        if (Seleccionado is not { } actual)
            return;
        var editor = new MotivoEditorViewModel($"Anular {actual.Numero}", "Se revertirá el efecto del reembolso.",
            "Motivo de la anulación", "Indique el motivo de la anulación.");
        if (_dialogos.MostrarEditor(editor))
            Aplicar(() => _servicio.AnularReembolso(actual.Id, editor.Motivo));
    }

    private void Aplicar(Action operacion)
    {
        try { operacion(); }
        catch (InvalidOperationException ex) { _dialogos.Informar("No se pudo completar el reembolso", ex.Message); }
        Recargar();
    }
}
