using ASO_ADMINIS.Desktop.Models;
using ASO_ADMINIS.Desktop.Services;

namespace ASO_ADMINIS.Desktop.ViewModels;

public enum OperacionVenta
{
    Reembolso,
    Liquidacion,
    AjusteCashea
}

public sealed class OperacionVentaEditorViewModel : CrudEditorViewModelBase
{
    private readonly OperacionVenta _operacion;
    private readonly IReadOnlyList<CuentaBancaria> _cuentas;
    private OpcionMonedaGasto _moneda;
    private OpcionPagoGasto? _cuenta;
    private Venta? _nota;
    private readonly Func<int, decimal>? _disponiblePorNota;
    private readonly decimal _disponibleInicial;
    private readonly bool _permiteAjusteCero;

    public OperacionVentaEditorViewModel(OperacionVenta operacion, string documento, decimal disponible,
        IReadOnlyList<CuentaBancaria> cuentas, IReadOnlyList<Venta>? notas = null, Func<int, decimal>? disponiblePorNota = null,
        bool permiteAjusteCero = false)
    {
        _operacion = operacion;
        Documento = documento;
        _disponibleInicial = disponible;
        _cuentas = cuentas;
        _disponiblePorNota = disponiblePorNota;
        _permiteAjusteCero = permiteAjusteCero;
        Notas = notas ?? [];
        _nota = Notas.FirstOrDefault();
        _moneda = Monedas[0];
        CargarCuentas();
    }

    public override string Titulo => _operacion switch
    {
        OperacionVenta.Reembolso => "Registrar reembolso",
        OperacionVenta.Liquidacion => "Registrar liquidación Cashea",
        _ => "Confirmar ajuste Cashea"
    };

    public override double AnchoEditor => Ancho.Estandar;
    public override string TextoAccion => "Registrar";
    public string Documento { get; }
    public bool EsReembolso => _operacion == OperacionVenta.Reembolso;
    public bool EsLiquidacion => _operacion == OperacionVenta.Liquidacion;
    public bool EsAjuste => _operacion == OperacionVenta.AjusteCashea;
    public bool PideCuenta => !EsAjuste;
    public string MontoEtiqueta => EsAjuste ? "Importe confirmado por Cashea (Bs)" : "Monto en la moneda de la operación";
    public string MontoAyuda => _permiteAjusteCero ? "Use 0 si el portal confirma que el ajuste no afecta lo financiado." : string.Empty;
    public IReadOnlyList<Venta> Notas { get; }
    public Venta? Nota
    {
        get => _nota;
        set { if (SetProperty(ref _nota, value)) OnPropertyChanged(nameof(DisponibleTexto)); }
    }

    public string DisponibleTexto => $"Disponible: Bs. {(Nota is { } nota && _disponiblePorNota is not null
        ? _disponiblePorNota(nota.Id) : _disponibleInicial):N2}";

    public IReadOnlyList<OpcionMonedaGasto> Monedas { get; } =
        [new(MonedaGasto.Bs, "Bolívares (Bs)"), new(MonedaGasto.Usd, "Dólares (US$)")];

    public OpcionMonedaGasto Moneda
    {
        get => _moneda;
        set { if (value is not null && SetProperty(ref _moneda, value)) CargarCuentas(); }
    }
    public IReadOnlyList<OpcionPagoGasto> Cuentas { get; private set; } = [];
    public OpcionPagoGasto? Cuenta
    {
        get => _cuenta;
        set => SetProperty(ref _cuenta, value);
    }
    public DateTime Fecha { get; set; } = DateTime.Today;
    public string Monto { get; set; } = string.Empty;
    public string Comision { get; set; } = string.Empty;
    public string Referencia { get; set; } = string.Empty;
    public string Motivo { get; set; } = string.Empty;
    public decimal MontoValor => decimal.TryParse(Monto, out var monto) ? monto : 0m;
    public decimal ComisionValor => string.IsNullOrWhiteSpace(Comision) ? 0m
        : decimal.TryParse(Comision, out var comision) ? comision : -1m;

    private void CargarCuentas()
    {
        var disponibles = _cuentas.Where(c => GastoVario.MonedaCoincide(Moneda.Valor, c.Moneda))
            .Select(c => new OpcionPagoGasto(c.Id, c.NombreConMoneda, c.Moneda));
        Cuentas = EsReembolso ? [new(null, "Efectivo del turno", ""), .. disponibles] : [.. disponibles];
        OnPropertyChanged(nameof(Cuentas));
        Cuenta = Cuentas.FirstOrDefault();
    }

    protected override bool Validar(out string? error)
    {
        error = _permiteAjusteCero && (!decimal.TryParse(Monto, out var monto) || !TesoreriaService.EsMonto(monto))
                ? "Indique el monto confirmado por Cashea, con hasta dos decimales."
            : !_permiteAjusteCero && MontoValor <= 0m ? "Indique un monto mayor que cero."
            : EsReembolso && Cuenta is null ? "Seleccione efectivo o una cuenta."
            : EsLiquidacion && (Cuenta is null || ComisionValor < 0m) ? "Indique la cuenta y una comisión válida."
            : EsAjuste && Nota is null ? "Seleccione la nota de crédito."
            : EsReembolso && string.IsNullOrWhiteSpace(Motivo) ? "Indique el motivo del reembolso."
            : (!EsReembolso || Cuenta?.CuentaId is not null) && string.IsNullOrWhiteSpace(Referencia) ? "Indique la referencia."
            : null;
        return error is null;
    }
}
