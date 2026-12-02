using System;
using System.Collections.Generic;
using ASO_ADMINIS.Desktop.Models;
using ASO_ADMINIS.Desktop.Services;

namespace ASO_ADMINIS.Desktop.ViewModels;

/// <summary>
/// Mover dinero de una cuenta a otra: del banco a la caja chica, o al revés.
///
/// No es un movimiento con un formulario distinto, es DOS movimientos —una salida y una
/// entrada— que tienen que nacer juntos, y por eso tiene editor propio en vez de resolverse
/// tecleando dos veces en <see cref="MovimientoBancoEditorViewModel"/>: dos altas sueltas
/// admiten que alguien haga la primera y se olvide de la segunda, y el disponible total del
/// centro cambiaría sin que nadie hubiera gastado nada.
///
/// El par lo escribe <see cref="Services.BancoService.Transferir"/>, que también los enlaza.
/// </summary>
public sealed class TransferenciaEditorViewModel : CrudEditorViewModelBase
{
    private readonly Func<DateTime, decimal?>? _bcv;

    public TransferenciaEditorViewModel(IReadOnlyList<CuentaBancaria> cuentas,
                                        CuentaBancaria? origenSugerido = null, Func<DateTime, decimal?>? bcv = null)
    {
        Cuentas = cuentas;
        _cuentaOrigen = origenSugerido;
        _bcv = bcv;
    }

    public override string Titulo => "Transferir entre cuentas";

    public override string TextoAccion => "Transferir";

    public override double AnchoEditor => Ancho.Estandar;

    public IReadOnlyList<CuentaBancaria> Cuentas { get; }

    /// <summary>Con una sola cuenta no hay a dónde transferir; la vista lo explica.</summary>
    public bool HayDondeTransferir => Cuentas.Count >= 2;

    /// <summary>El negado, para el aviso de la vista: no hay converter de bool invertido.</summary>
    public bool NoHayDondeTransferir => !HayDondeTransferir;

    public string AvisoCuentasInsuficientes =>
        "Hace falta al menos otra cuenta activa para poder transferir.";

    private CuentaBancaria? _cuentaOrigen;
    public CuentaBancaria? CuentaOrigen
    {
        get => _cuentaOrigen;
        set { if (SetProperty(ref _cuentaOrigen, value)) CambiaronCuentas(); }
    }

    private CuentaBancaria? _cuentaDestino;
    public CuentaBancaria? CuentaDestino
    {
        get => _cuentaDestino;
        set { if (SetProperty(ref _cuentaDestino, value)) CambiaronCuentas(); }
    }

    private string _monto = string.Empty;
    public string Monto
    {
        get => _monto;
        set { if (SetProperty(ref _monto, value)) OnPropertyChanged(nameof(TasaEfectivaTexto)); }
    }

    private DateTime _fecha = DateTime.Today;
    public DateTime Fecha
    {
        get => _fecha;
        set { if (SetProperty(ref _fecha, value)) OnPropertyChanged(nameof(BcvTexto)); }
    }

    private string _concepto = string.Empty;
    public string Concepto
    {
        get => _concepto;
        set => SetProperty(ref _concepto, value);
    }

    private string _referencia = string.Empty;
    public string Referencia
    {
        get => _referencia;
        set => SetProperty(ref _referencia, value);
    }

    public decimal MontoValor => decimal.TryParse(Monto, out var monto) ? monto : 0m;
    public bool EsCambio => CuentaOrigen is { } o && CuentaDestino is { } d &&
        ImportesPorMoneda.Normalizar(o.Moneda) != ImportesPorMoneda.Normalizar(d.Moneda);
    public string EtiquetaMonto => EsCambio ? $"Importe debitado ({CuentaOrigen?.Moneda})" : "Monto";
    public string EtiquetaAbono => $"Importe acreditado ({CuentaDestino?.Moneda})";
    private string _acreditado = string.Empty;
    public string Acreditado
    {
        get => _acreditado;
        set { if (SetProperty(ref _acreditado, value)) OnPropertyChanged(nameof(TasaEfectivaTexto)); }
    }
    public decimal AcreditadoValor => decimal.TryParse(Acreditado, out var valor) ? valor : 0m;
    public string TasaEfectivaTexto => EsCambio && MontoValor > 0 && AcreditadoValor > 0 &&
        TesoreriaService.EsMonto(MontoValor) && TesoreriaService.EsMonto(AcreditadoValor)
        ? $"Tasa efectiva Bs {BancoService.TasaTransferencia(CuentaOrigen!, MontoValor, AcreditadoValor):N6} por USD"
        : string.Empty;
    public string BcvTexto => EsCambio && _bcv?.Invoke(Fecha) is { } tasa ? $"BCV referencial Bs {tasa:N4} por USD" : string.Empty;
    public string Comision { get; set; } = string.Empty;
    public CuentaBancaria? CuentaComision { get; set; }
    public IReadOnlyList<CuentaBancaria> CuentasComision => new[] { CuentaOrigen, CuentaDestino }.OfType<CuentaBancaria>().ToList();
    public decimal ComisionValor => EsCambio && Montos.Leer(Comision, out var valor) ? valor : 0m;

    private void CambiaronCuentas()
    {
        CuentaComision = null;
        foreach (var propiedad in new[] { nameof(EsCambio), nameof(EtiquetaMonto), nameof(EtiquetaAbono),
                     nameof(TasaEfectivaTexto), nameof(BcvTexto), nameof(CuentasComision), nameof(CuentaComision) })
            OnPropertyChanged(propiedad);
    }

    protected override bool Validar(out string? error)
    {
        if (!HayDondeTransferir)
        {
            error = AvisoCuentasInsuficientes;
            return false;
        }

        if (CuentaOrigen is null)
        {
            error = "Seleccione la cuenta de origen.";
            return false;
        }

        if (CuentaDestino is null)
        {
            error = "Seleccione la cuenta de destino.";
            return false;
        }

        if (CuentaOrigen.Id == CuentaDestino.Id)
        {
            error = "La cuenta de origen y la de destino deben ser distintas.";
            return false;
        }

        if (MontoValor <= 0 || !TesoreriaService.EsMonto(MontoValor))
        {
            error = "El monto debe ser un número mayor que cero.";
            return false;
        }

        if (EsCambio && (!BancoService.PermiteCambio(CuentaOrigen, CuentaDestino) || AcreditadoValor <= 0 ||
            !TesoreriaService.EsMonto(AcreditadoValor) || string.IsNullOrWhiteSpace(Referencia)))
        {
            error = "Para una transferencia Bs ↔ USD indique el importe acreditado y la referencia del comprobante.";
            return false;
        }
        if (EsCambio && (!Montos.Leer(Comision, out var comision) || !TesoreriaService.EsMonto(comision) ||
            (comision > 0 && CuentaComision is null)))
        {
            error = "Revise el importe y la cuenta de la comisión cobrada por separado.";
            return false;
        }

        var apertura = CuentaOrigen.FechaApertura > CuentaDestino.FechaApertura
            ? CuentaOrigen.FechaApertura
            : CuentaDestino.FechaApertura;

        if (Fecha.Date < apertura.Date)
        {
            error = $"La fecha no puede ser anterior a la apertura de las cuentas " +
                    $"({apertura:dd/MM/yyyy}).";
            return false;
        }

        error = null;
        return true;
    }
}
