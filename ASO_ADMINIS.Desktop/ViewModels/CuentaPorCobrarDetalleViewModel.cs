using System.Windows.Input;
using ASO_ADMINIS.Desktop.Models;
using ASO_ADMINIS.Desktop.Services;

namespace ASO_ADMINIS.Desktop.ViewModels;

public sealed class CuentaPorCobrarDetalleViewModel : DetalleViewModelBase<CuentaPorCobrar>
{
    private readonly CuentasPorCobrarService _servicio;
    private readonly IServicioDialogo _dialogos;
    private readonly ISesionActual _sesion;
    private AplicacionSaldoCliente? _aplicacionSeleccionada;

    public CuentaPorCobrarDetalleViewModel(CuentaPorCobrar cuenta, CuentasPorCobrarService servicio,
                                           IServicioDialogo dialogos, ISesionActual sesion) : base(cuenta)
    {
        _servicio = servicio;
        _dialogos = dialogos;
        _sesion = sesion;
        Movimientos = servicio.Movimientos(cuenta.Id);
        Recibos = servicio.Cobros(cuenta.Id);
        Cuotas = PlanCuotasCredito.Cuotas(cuenta, Movimientos);
        Aplicaciones = servicio.Aplicaciones(cuenta.Id);
        Cargos = servicio.Cargos(cuenta.Id);
        RetencionesIslr = servicio.RetencionesIslr(cuenta.Id);
        RegistrarCargoCommand = new RelayCommand(RegistrarCargo, () => servicio.PuedeGestionarCargos);
        RevertirCargoCommand = new RelayCommand<CargoCliente>(cargo =>
        {
            if (cargo is not null)
                RevertirAjuste(cargo.TipoTexto, motivo => _servicio.RevertirCargo(cargo.Id, motivo));
        }, cargo => servicio.PuedeGestionarCargos && cargo is { FechaReversion: null });
        RegistrarIslrCommand = new RelayCommand(RegistrarIslr,
            () => servicio.PuedeGestionarIslr && Documento.SaldoBs > 0m);
        RevertirIslrCommand = new RelayCommand<RetencionIslrRecibida>(retencion =>
        {
            if (retencion is not null)
                RevertirAjuste($"comprobante {retencion.Numero} en todas sus facturas", motivo => _servicio.RevertirRetencionIslr(retencion.Id, motivo));
        }, retencion => servicio.PuedeGestionarIslr && retencion is { FechaReversion: null });
        AnularCobroCommand = new RelayCommand(AnularCobro,
            () => ReciboSeleccionado is { Vigente: true } && sesion.Puede(Permisos.CuentasPorCobrar.AnularCobro));
        ImprimirReciboCommand = new RelayCommand(ImprimirRecibo, () => ReciboSeleccionado is not null);
        AplicarSaldoCommand = new RelayCommand(AplicarSaldo, () => Documento.SaldoBs < 0m && _servicio.PuedeAplicarSaldo);
        RevertirSaldoCommand = new RelayCommand(RevertirSaldo,
            () => AplicacionSeleccionada is { FechaReversion: null } && _servicio.PuedeAplicarSaldo);
    }

    public override string Titulo => $"Estado de cuenta · factura {Documento.NumeroFactura}";
    public override double AnchoEditor => Ancho.Amplio;
    public IReadOnlyList<MovimientoCuentaPorCobrar> Movimientos { get; }
    public IReadOnlyList<CobroCliente> Recibos { get; }
    public IReadOnlyList<CuotaCredito> Cuotas { get; }
    public IReadOnlyList<AplicacionSaldoCliente> Aplicaciones { get; }
    public IReadOnlyList<CargoCliente> Cargos { get; }
    public IReadOnlyList<RetencionIslrRecibida> RetencionesIslr { get; }
    public ICommand RegistrarCargoCommand { get; }
    public ICommand RevertirCargoCommand { get; }
    public ICommand RegistrarIslrCommand { get; }
    public ICommand RevertirIslrCommand { get; }
    public bool TieneAplicaciones => Aplicaciones.Count > 0;
    public ICommand AplicarSaldoCommand { get; }
    public ICommand RevertirSaldoCommand { get; }
    public AplicacionSaldoCliente? AplicacionSeleccionada
    {
        get => _aplicacionSeleccionada;
        set { if (SetProperty(ref _aplicacionSeleccionada, value)) CommandManager.InvalidateRequerySuggested(); }
    }
    public bool TieneRecibos => Recibos.Count > 0;
    public bool NoTieneRecibos => !TieneRecibos;
    public ICommand AnularCobroCommand { get; }
    public ICommand ImprimirReciboCommand { get; }
    public string PagoInicialTexto => Documento.PagoInicialBs.ToString("N2");
    public string TasaTexto => $"Bs {Documento.TasaCambioEmision:N4} por US$ (tasa de emisión)";

    private CobroCliente? _reciboSeleccionado;
    public CobroCliente? ReciboSeleccionado
    {
        get => _reciboSeleccionado;
        set
        {
            if (SetProperty(ref _reciboSeleccionado, value))
                CommandManager.InvalidateRequerySuggested();
        }
    }

    private void AnularCobro()
    {
        if (ReciboSeleccionado is not { } recibo)
            return;
        var editor = new MotivoEditorViewModel($"Anular recibo {recibo.Numero}",
            $"Factura {Documento.NumeroFactura} · Bs {recibo.MontoBs:N2}",
            "Motivo de la anulación", "Indique el motivo de la anulación.");
        if (!_dialogos.MostrarEditor(editor))
            return;
        try
        {
            _servicio.AnularCobro(recibo, editor.Motivo, _sesion.UsuarioActual?.Id ?? 0);
            Cerrar(true);
        }
        catch (InvalidOperationException ex)
        {
            _dialogos.Informar("No se pudo anular el cobro", ex.Message);
        }
    }

    private void AplicarSaldo()
    {
        var destinos = _servicio.DestinosSaldo(Documento);
        if (destinos.Count == 0)
        {
            _dialogos.Informar("Saldo a favor", "Este cliente no tiene otra cuenta abierta con deuda.");
            return;
        }
        var editor = new AplicarSaldoClienteEditorViewModel(Documento, destinos);
        if (_dialogos.MostrarEditor(editor) && editor.Destino is { } destino)
            EjecutarAplicacion(() => _servicio.AplicarSaldo(Documento.Id, destino.Id, editor.Importe,
                _sesion.UsuarioActual?.Id ?? 0));
    }

    private void RevertirSaldo()
    {
        if (AplicacionSeleccionada is not { } aplicacion)
            return;
        var editor = new MotivoEditorViewModel($"Revertir {aplicacion.Numero}",
            $"Se restituirán Bs {aplicacion.MontoBs:N2} entre las dos cuentas.",
            "Motivo de la reversión", "Indique el motivo de la reversión.");
        if (_dialogos.MostrarEditor(editor))
            EjecutarAplicacion(() => _servicio.RevertirSaldo(aplicacion.Id, editor.Motivo, _sesion.UsuarioActual?.Id ?? 0));
    }

    private void EjecutarAplicacion(Action accion)
    {
        try { accion(); Cerrar(true); }
        catch (InvalidOperationException ex) { _dialogos.Informar("No se pudo actualizar el saldo a favor", ex.Message); }
    }

    private void RegistrarCargo()
    {
        var editor = new CargoClienteEditorViewModel(_servicio.NotasParaVincular(Documento.Id));
        if (_dialogos.MostrarEditor(editor))
            EjecutarAjuste(() => _servicio.RegistrarCargo(Documento.Id, editor.Tipo!.Valor, editor.Fecha!.Value,
                editor.Vencimiento!.Value, editor.MontoValor, editor.Concepto, editor.Referencia, editor.Nota?.Id));
    }

    private void RegistrarIslr()
    {
        var editor = new RetencionIslrEditorViewModel(Documento, _servicio.DeudasCliente(Documento.ClienteId));
        if (_dialogos.MostrarEditor(editor))
            EjecutarAjuste(() => _servicio.RegistrarRetencionIslr(Documento.ClienteId, editor.AgenteRif,
                editor.Numero, editor.Fecha!.Value, editor.TotalValor, editor.Aplicaciones()));
    }

    private void RevertirAjuste(string ajuste, Action<string> revertir)
    {
        var editor = new MotivoEditorViewModel($"Revertir {ajuste}", "La reversión quedará en el historial de la cuenta.",
            "Motivo de la reversión", "Indique el motivo de la reversión.");
        if (_dialogos.MostrarEditor(editor))
            EjecutarAjuste(() => revertir(editor.Motivo));
    }

    private void EjecutarAjuste(Action accion)
    {
        try { accion(); Cerrar(true); }
        catch (InvalidOperationException ex) { _dialogos.Informar("No se pudo actualizar el estado de cuenta", ex.Message); }
    }

    private void ImprimirRecibo()
    {
        if (ReciboSeleccionado is not { } recibo)
            return;
        try
        {
            var organizacion = Ambito.Actual ?? throw new InvalidOperationException("No hay una organización activa.");
            var comprobante = new ComprobanteNoFiscal(
                organizacion.RazonSocial, organizacion.Rif, organizacion.DireccionFiscal, organizacion.Telefono,
                $"Recibo de cobro {recibo.Numero}", ComprobanteNoFiscal.TextoBanda,
                [("Fecha", recibo.FechaTexto), ("Factura", Documento.NumeroFactura),
                 ("Método", recibo.MetodoTexto), ("Referencia", string.IsNullOrWhiteSpace(recibo.Referencia) ? "—" : recibo.Referencia),
                 ("Estado", recibo.EstadoTexto)],
                [("RIF / C.I.", Documento.ClienteRif), ("Nombre", Documento.ClienteNombre)],
                [new ComprobanteNoFiscal.Renglon("1", $"Abono a la factura {Documento.NumeroFactura}",
                    recibo.MontoBs.ToString("N2"), "—", recibo.MontoBs.ToString("N2"))],
                [], recibo.MontoBs.ToString("N2"), recibo.EsDivisa ? $"US$ {recibo.MontoDivisa:N2}" : string.Empty,
                [(recibo.MetodoTexto, $"Bs {recibo.MontoBs:N2}", recibo.Referencia)],
                ["Recibo administrativo de cobranza; no sustituye la factura fiscal.",
                 recibo.Vigente ? "Gracias por su pago." : $"ANULADO: {recibo.MotivoAnulacion}"],
                $"Recibo-{recibo.Numero}.pdf");
            ComprobanteImpreso.Imprimir(comprobante);
        }
        catch (Exception ex)
        {
            _dialogos.Informar("No se pudo imprimir el recibo", ex.Message);
        }
    }
}
