using System.Windows.Input;
using ASO_ADMINIS.Desktop.Configuration;
using ASO_ADMINIS.Desktop.Models;
using ASO_ADMINIS.Desktop.Navigation;
using ASO_ADMINIS.Desktop.Services;

namespace ASO_ADMINIS.Desktop.ViewModels;

public sealed class CasheaViewModel : PantallaViewModelBase
{
    private readonly OperacionesVentaService _servicio;
    private readonly IServicioDialogo _dialogos = new ServicioDialogo();
    private SaldoCashea? _seleccionado;

    public CasheaViewModel(Modulo modulo, Submodulo submodulo) : base(modulo, submodulo)
    {
        _servicio = DataSourceFactory.CrearOperacionesVenta(SesionActual.Instancia);
        LiquidarCommand = new RelayCommand(() => Registrar(false),
            () => _servicio.PuedeConciliar && Seleccionado is { Pendiente: > 0m });
        AjustarCommand = new RelayCommand(() => Registrar(true),
            () => _servicio.PuedeConciliar && Seleccionado is { TieneAjustesPorConfirmar: true });
        Recargar();
    }

    public ICommand LiquidarCommand { get; }
    public ICommand AjustarCommand { get; }
    public IReadOnlyList<SaldoCashea> Saldos { get; private set; } = [];
    public IReadOnlyList<MovimientoCashea> Movimientos { get; private set; } = [];
    public SaldoCashea? Seleccionado
    {
        get => _seleccionado;
        set { if (SetProperty(ref _seleccionado, value)) CargarMovimientos(); }
    }

    public override void Recargar()
    {
        var id = Seleccionado?.Factura.Id;
        Saldos = _servicio.PuedeConciliar ? _servicio.SaldosCashea() : [];
        OnPropertyChanged(nameof(Saldos));
        Seleccionado = Saldos.FirstOrDefault(s => s.Factura.Id == id) ?? Saldos.FirstOrDefault();
        CargarMovimientos();
    }

    private void CargarMovimientos()
    {
        Movimientos = Seleccionado is { } saldo && _servicio.PuedeConciliar
            ? _servicio.MovimientosCashea(saldo.Factura.Id) : [];
        OnPropertyChanged(nameof(Movimientos));
        CommandManager.InvalidateRequerySuggested();
    }

    private void Registrar(bool ajuste)
    {
        if (Seleccionado is not { } saldo)
            return;
        try
        {
            var editor = new OperacionVentaEditorViewModel(
                ajuste ? OperacionVenta.AjusteCashea : OperacionVenta.Liquidacion, saldo.Factura.NumeroComercial,
                saldo.Pendiente, _servicio.CuentasActivas(),
                ajuste ? _servicio.NotasCashea(saldo.Factura.Id) : null,
                ajuste ? _servicio.AjustePendiente : null,
                permiteAjusteCero: ajuste && _servicio.UsaOrdenCashea(saldo.Factura.Id));
            if (_dialogos.MostrarEditor(editor))
                _servicio.RegistrarCashea(saldo.Factura.Id, editor.Nota?.Id, editor.Fecha, editor.Referencia,
                    editor.MontoValor, editor.ComisionValor, editor.Cuenta?.CuentaId);
        }
        catch (InvalidOperationException ex)
        {
            _dialogos.Informar("No se pudo completar la conciliación", ex.Message);
        }
        Recargar();
    }
}
