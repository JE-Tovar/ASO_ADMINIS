using System.Collections.ObjectModel;
using System.Windows.Input;
using ASO_ADMINIS.Desktop.Models;
using ASO_ADMINIS.Desktop.Services;

namespace ASO_ADMINIS.Desktop.ViewModels;

public sealed class OrdenCasheaEditorViewModel : CrudEditorViewModelBase
{
    private Venta _borrador;
    private readonly VentasService _ventas;
    private readonly IServicioDialogo _dialogos;
    private string _inicial = string.Empty;

    internal OrdenCasheaEditorViewModel(Venta borrador, VentasService ventas, IServicioDialogo dialogos)
    {
        _borrador = borrador;
        _ventas = ventas;
        _dialogos = dialogos;
        AgregarPagoCommand = new RelayCommand(() => AgregarPago());
        CobrarRestoCommand = new RelayCommand<PagoVentaEditorViewModel>(pago =>
        {
            if (MontoParaCompletarInicial(pago) is { } monto)
                pago.Monto = monto.ToString("0.##");
        }, pago => MontoParaCompletarInicial(pago).HasValue);
        QuitarPagoCommand = new RelayCommand<PagoVentaEditorViewModel>(p =>
        {
            if (p is null)
                return;
            p.Cambio -= CambioPago;
            Pagos.Remove(p);
            Recalcular();
        }, _ => Pagos.Count > 1);

        foreach (var pago in borrador.Pagos.Where(p => p.Metodo != MetodoPago.Cashea))
            AgregarPago(pago);
        if (Pagos.Count == 0)
            AgregarPago();
    }

    public override string Titulo => "Pago con Cashea";
    public override double AnchoEditor => Ancho.Estandar;
    public override string TextoAccion => "Guardar confirmación";
    public string Cliente => $"{_borrador.ClienteNombre} · {_borrador.ClienteRif}".Trim(' ', '·');
    public string Caja => _ventas.CajaCashea;
    public string Tasa => $"Bs. {_borrador.TasaCambioUsada:N4} por US$";
    public string AvisoEmisor => _ventas.Emisor.EsFiscal ? string.Empty :
        "Emisor simulado. Use esta ventana solo para pruebas, sin cobrar en el Portal de Aliados.";
    public string Numero { get; set; } = string.Empty;
    internal Venta? Confirmada { get; private set; }
    public ObservableCollection<PagoVentaEditorViewModel> Pagos { get; } = [];
    public RelayCommand AgregarPagoCommand { get; }
    public RelayCommand<PagoVentaEditorViewModel> CobrarRestoCommand { get; }
    public RelayCommand<PagoVentaEditorViewModel> QuitarPagoCommand { get; }
    public string TotalTexto { get; private set; } = string.Empty;
    public string CuadreTexto { get; private set; } = string.Empty;

    public string Inicial
    {
        get => _inicial;
        set { if (SetProperty(ref _inicial, value)) Recalcular(); }
    }

    public string Financiado { get; private set; } = string.Empty;

    internal void ActualizarFactura(Venta borrador)
    {
        _borrador = borrador;
        ErrorValidacion = null;
        OnPropertyChanged(nameof(Cliente));
        Recalcular();
    }

    private void AgregarPago(VentaPago? original = null)
    {
        var pago = new PagoVentaEditorViewModel(_borrador.TasaCambioUsada);
        if (original is not null)
        {
            pago.MetodoSeleccionado = pago.MetodosPago.Single(m => m.Valor == original.Metodo);
            pago.Monto = (original.EsDivisa ? original.MontoDivisa : original.MontoBs).ToString("0.00");
            pago.Referencia = original.Referencia;
        }
        pago.Cambio += CambioPago;
        Pagos.Add(pago);
        Recalcular();
    }

    private void CambioPago(object? sender, EventArgs e) => Recalcular();

    private decimal? MontoParaCompletarInicial(PagoVentaEditorViewModel pago)
    {
        if (!Pagos.Contains(pago) || pago.MetodoSeleccionado is null || !MontoValido(Inicial))
            return null;
        var pendiente = LeerMonto(Inicial) - Pagos.Sum(MontoPagadoBs);
        if (pendiente <= 0m)
            return null;

        var objetivoBs = MontoPagadoBs(pago) + pendiente;
        if (!pago.EsDivisa)
            return objetivoBs;
        var tasa = _borrador.TasaCambioUsada;
        if (tasa <= 0m)
            return null;

        // Si el centavo superior se pasa de la inicial, el saldo se puede completar en Bs.
        var monto = Math.Ceiling(objetivoBs / tasa * 100m) / 100m;
        if (CalculoFiscal.Redondear(monto * tasa) > objetivoBs)
            monto -= 0.01m;
        return TesoreriaService.EsMonto(monto) && CalculoFiscal.Redondear(monto * tasa) > MontoPagadoBs(pago)
            ? monto : null;
    }

    private static decimal MontoPagadoBs(PagoVentaEditorViewModel pago) =>
        pago.MetodoSeleccionado is not null && MontoValido(pago.Monto) ? pago.Construir().MontoBs : 0m;

    private Venta Construir()
    {
        var venta = _borrador.Clonar();
        venta.Pagos = [.. Pagos.Where(p => p.MetodoSeleccionado is not null && MontoValido(p.Monto)).Select(p => p.Construir())];
        _ventas.Preparar(venta, aplicarDescuentoAutomatico: false);
        var financiado = MontoValido(Inicial) ? Math.Max(0m, venta.Total - LeerMonto(Inicial)) : 0m;
        venta.Pagos.Add(new VentaPago { Metodo = MetodoPago.Cashea, MontoBs = financiado, Referencia = Numero.Trim() });
        venta.Vuelto = Math.Max(0m, -CalculoFiscal.Pendiente(venta));
        return venta;
    }

    private void Recalcular()
    {
        var venta = Construir();
        TotalTexto = $"Bs. {venta.Total:N2}";
        Financiado = MontoValido(Inicial) ? venta.Pagos[^1].MontoBs.ToString("0.00") : string.Empty;
        var pagado = venta.Pagos.Where(p => p.Metodo != MetodoPago.Cashea).Sum(p => p.MontoBs);
        CuadreTexto = $"Recibido Bs. {pagado:N2} · Vuelto Bs. {venta.Vuelto:N2}";
        if (MontoValido(Inicial) && LeerMonto(Inicial) > pagado)
            CuadreTexto += $" · Falta de la inicial Bs. {LeerMonto(Inicial) - pagado:N2}";
        OnPropertyChanged(nameof(TotalTexto));
        OnPropertyChanged(nameof(Financiado));
        OnPropertyChanged(nameof(CuadreTexto));
        CommandManager.InvalidateRequerySuggested();
    }

    protected override bool Validar(out string? error)
    {
        error = Numero.Trim().Length is 0 or > 60 ? "Indique el número de orden del portal."
            : !MontoValido(Inicial) ? "Indique la inicial en bolívares, con hasta dos decimales."
            : Pagos.Any(p => (p.MetodoSeleccionado is not null || !string.IsNullOrWhiteSpace(p.Monto)) &&
                             (p.MetodoSeleccionado is null || !MontoValido(p.Monto)))
                ? "Indique el medio y monto válido de cada pago de la inicial."
            : null;
        if (error is not null)
            return false;
        try
        {
            var venta = Construir();
            var financiado = venta.Pagos[^1].MontoBs;
            if (financiado <= 0m)
            {
                error = "La inicial debe ser menor que el total de la factura.";
                return false;
            }
            var inicial = LeerMonto(Inicial);
            VentasService.VerificarImportesCashea(venta, inicial, financiado);
            var confirmacion = new ConfirmacionPagoCasheaViewModel(Numero.Trim(), inicial, financiado);
            if (!_dialogos.MostrarEditor(confirmacion))
                return false;

            Confirmada = _ventas.ConfirmarOrdenCashea(venta, inicial, financiado);
            return true;
        }
        catch (InvalidOperationException ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static decimal LeerMonto(string texto) => decimal.TryParse(texto, out var monto) ? monto : 0m;
    private static bool MontoValido(string texto) =>
        decimal.TryParse(texto, out var monto) && monto > 0m && TesoreriaService.EsMonto(monto);
}

public sealed class ConfirmacionPagoCasheaViewModel(string orden, decimal inicial, decimal financiado) : CrudEditorViewModelBase
{
    public override string Titulo => "Confirmar pago Cashea";
    public override string TextoAccion => "Aceptar";
    public string Orden { get; } = orden;
    public string Inicial { get; } = $"Bs. {inicial:N2}";
    public string Financiado { get; } = $"Bs. {financiado:N2}";

    protected override bool Validar(out string? error)
    {
        error = null;
        return true;
    }
}
