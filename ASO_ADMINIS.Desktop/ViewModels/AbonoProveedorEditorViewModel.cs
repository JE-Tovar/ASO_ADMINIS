using System.Windows.Input;
using ASO_ADMINIS.Desktop.Models;
using ASO_ADMINIS.Desktop.Services;

namespace ASO_ADMINIS.Desktop.ViewModels;

public sealed class AbonoProveedorEditorViewModel : CrudEditorViewModelBase
{
    private readonly FacturaProveedor _factura;
    private readonly Func<DateTime, TasaCambio?> _tasa;
    private DateTime _fecha = DateTime.Today;
    private string _monto = "";
    private bool _saldar;
    private OpcionMonedaGasto? _moneda;
    private CuentaBancaria? _cuenta;

    public AbonoProveedorEditorViewModel(FacturaProveedor factura, IReadOnlyList<CuentaBancaria> cuentas,
        Func<DateTime, TasaCambio?> tasa, bool vieneDeAlmacen)
    {
        _factura = factura;
        _tasa = tasa;
        Cuentas = cuentas.Where(c => ImportesPorMoneda.Reconocer(c.Moneda).HasValue).ToList();
        _cuenta = Cuentas.Count == 1 ? Cuentas[0] : null;
        var propuesta = factura.MonedaDeuda ?? (vieneDeAlmacen ? MonedaGasto.Usd : (MonedaGasto?)null);
        _moneda = Monedas.FirstOrDefault(m => m.Valor == propuesta);
    }

    public override string Titulo => $"Abonar a la factura {_factura.NumeroDocumento}";
    public override string TextoAccion => "Registrar abono";
    public override double AnchoEditor => Ancho.Estandar;
    public string SaldoTexto => $"Saldo: {_factura.Saldo:N2} {Moneda?.Texto}";
    public bool RequiereConfirmacion => _factura.MonedaDeuda is null;
    public bool MonedaConfirmada { get; set; }
    public IReadOnlyList<OpcionMonedaGasto> Monedas { get; } =
        [new(MonedaGasto.Bs, "Bs"), new(MonedaGasto.Usd, "US$")];
    public IReadOnlyList<CuentaBancaria> Cuentas { get; }
    public CuentaBancaria? Cuenta
    {
        get => _cuenta;
        set { if (SetProperty(ref _cuenta, value)) Refrescar(); }
    }
    public OpcionMonedaGasto? Moneda
    {
        get => _moneda;
        set { if (SetProperty(ref _moneda, value)) Refrescar(); }
    }
    public DateTime Fecha
    {
        get => _fecha;
        set { if (SetProperty(ref _fecha, value)) Refrescar(); }
    }
    public string Monto
    {
        get => _monto;
        set { if (SetProperty(ref _monto, value)) Refrescar(); }
    }
    public bool Saldar
    {
        get => _saldar;
        set { if (SetProperty(ref _saldar, value)) Refrescar(); }
    }
    public bool AdmiteImporte => !Saldar;
    public string Referencia { get; set; } = "";
    public decimal MontoValor => decimal.TryParse(Monto, out var valor) ? valor : 0m;
    public AsientoBanco Asiento => new(Cuenta?.Id ?? 0, Fecha, Referencia);
    public CotizacionAbono? CotizacionConfirmada { get; private set; }

    public string VistaPrevia
    {
        get
        {
            if (Cuenta is null || Moneda is null || (!Saldar && MontoValor <= 0m))
                return "";
            try
            {
                var c = Cotizar();
                var tasa = c.TasaBcv is { } valor ? $"BCV {valor:N4} Bs/US$" : "Sin tasa BCV aplicable";
                return $"Sale de Banco: {Cuenta.Moneda} {c.MontoPago:N2} · Aplica a la deuda: {Moneda.Texto} {c.MontoAplicado:N2} · {tasa}";
            }
            catch (InvalidOperationException ex) { return ex.Message; }
        }
    }

    private CotizacionAbono Cotizar() => CuentasPorPagarService.Cotizar(_factura.Saldo,
        Moneda!.Valor, ImportesPorMoneda.Reconocer(Cuenta!.Moneda)!.Value, MontoValor, Saldar, _tasa(Fecha)?.Valor);

    protected override bool Validar(out string? error)
    {
        if (Moneda is null || (RequiereConfirmacion && !MonedaConfirmada))
        {
            error = "Confirme la moneda de la factura antes del abono.";
            return false;
        }
        if (Cuenta is null)
        {
            error = "Seleccione la cuenta bancaria.";
            return false;
        }
        try
        {
            CotizacionConfirmada = Cotizar();
            error = null;
            return true;
        }
        catch (InvalidOperationException ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private void Refrescar()
    {
        OnPropertyChanged(nameof(AdmiteImporte));
        OnPropertyChanged(nameof(SaldoTexto));
        OnPropertyChanged(nameof(VistaPrevia));
    }
}

public sealed class HistorialAbonosProveedorViewModel : DetalleViewModelBase<FacturaProveedor>
{
    private AbonoProveedor? _seleccionado;

    public HistorialAbonosProveedorViewModel(FacturaProveedor factura, CuentasPorPagarService servicio,
        IServicioDialogo dialogos, ISesionActual sesion) : base(factura)
    {
        Abonos = servicio.Abonos(factura.Id);
        AnularAbonoCommand = new RelayCommand(() =>
        {
            if (Seleccionado is not { } abono)
                return;
            var editor = new MotivoEditorViewModel($"Anular {abono.Numero}",
                $"Factura {Documento.NumeroDocumento} · {abono.PagoTexto}", "Motivo", "Indique el motivo de la anulación.");
            if (!dialogos.MostrarEditor(editor))
                return;
            try
            {
                servicio.AnularAbono(abono.Id, editor.Motivo, sesion.UsuarioActual?.Id ?? 0);
                Cerrar(true);
            }
            catch (InvalidOperationException ex) { dialogos.Informar("No se pudo anular el abono", ex.Message); }
        }, () => Seleccionado is { Vigente: true } && sesion.Puede(Permisos.Finanzas.Anular));
    }

    public override string Titulo => $"Abonos · factura {Documento.NumeroDocumento}";
    public override double AnchoEditor => Ancho.Amplio;
    public IReadOnlyList<AbonoProveedor> Abonos { get; }
    public string PagoHistoricoTexto => Abonos.Count == 0 && Documento.FechaPago is { } fecha
        ? fecha.ToString("dd/MM/yyyy") : "";
    public ICommand AnularAbonoCommand { get; }
    public AbonoProveedor? Seleccionado
    {
        get => _seleccionado;
        set { if (SetProperty(ref _seleccionado, value)) CommandManager.InvalidateRequerySuggested(); }
    }
}
