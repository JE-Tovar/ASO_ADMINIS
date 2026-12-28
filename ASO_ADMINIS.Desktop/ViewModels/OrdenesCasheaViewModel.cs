using ASO_ADMINIS.Desktop.Models;
using ASO_ADMINIS.Desktop.Services;

namespace ASO_ADMINIS.Desktop.ViewModels;

public sealed class OrdenesCasheaViewModel : CrudEditorViewModelBase
{
    private readonly VentasService _ventas;
    private readonly int _usuarioId;
    private readonly IServicioDialogo _dialogos;
    private OrdenCashea? _seleccionada;
    private bool _confirmacion;

    internal OrdenesCasheaViewModel(VentasService ventas, int usuarioId, int? facturaId, IServicioDialogo dialogos)
    {
        _ventas = ventas;
        _usuarioId = usuarioId;
        _dialogos = dialogos;
        Ordenes = ventas.OrdenesCasheaPendientes();
        Seleccionada = Ordenes.FirstOrDefault(o => facturaId.HasValue && o.FacturaId == facturaId)
            ?? Ordenes.FirstOrDefault();
    }

    public override string Titulo => "Órdenes Cashea";
    public override double AnchoEditor => Ancho.Estandar;
    public override string TextoAccion => Seleccionada?.Estado switch
    {
        EstadoOrdenCashea.InicialConfirmada when _ventas.TipoPendienteCashea(Seleccionada) == TipoDocumentoVenta.OrdenEntrega
            => "Registrar ODE",
        EstadoOrdenCashea.InicialConfirmada => "Facturar",
        EstadoOrdenCashea.EmisionPorRevisar => "Habilitar reintento",
        _ => "Confirmar vínculo"
    };

    public IReadOnlyList<OrdenCashea> Ordenes { get; }
    public OrdenCashea? Seleccionada
    {
        get => _seleccionada;
        set
        {
            if (!SetProperty(ref _seleccionada, value))
                return;
            Confirmacion = false;
            foreach (var nombre in new[] { nameof(TextoAccion), nameof(PideClave), nameof(PideConfirmacion),
                     nameof(EnRevision), nameof(ParaVincular), nameof(EntregaTexto) })
                OnPropertyChanged(nombre);
        }
    }

    public string EntregaTexto => Seleccionada is { Estado: EstadoOrdenCashea.InicialConfirmada } orden &&
        _ventas.NumeroOdeCashea(orden) is { } numero ? $"ODE {numero} · Pendiente de factura" : string.Empty;

    public bool EnRevision => Seleccionada?.Estado == EstadoOrdenCashea.EmisionPorRevisar;
    public bool ParaVincular => Seleccionada?.Estado == EstadoOrdenCashea.FacturaPorVincular;
    public bool PideConfirmacion => EnRevision && _ventas.PuedeRevisarCashea;
    public bool Confirmacion { get => _confirmacion; set => SetProperty(ref _confirmacion, value); }
    public bool PideClave => Seleccionada is { } orden && _ventas.OrdenCasheaRequiereClave(orden);
    public Func<string>? TomarClave { get; set; }
    internal Venta? Emitida { get; private set; }

    private Venta? Facturar(OrdenCashea orden, CierreVentaEditorViewModel cierre, string clave)
    {
        Venta factura;
        try
        {
            factura = _ventas.EmitirOrdenCashea(orden.Numero, _usuarioId, clave: clave, diferencia: cierre.Diferencia);
        }
        catch (InvalidOperationException ex) when (ex.InnerException is Services.Fiscal.EmisorFiscalException)
        {
            var papel = new ContingenciaEditorViewModel(ex.Message, cierre.Vista, _ventas,
                permitirOde: !cierre.Vista.FacturaDeOrdenEntrega && _ventas.PuedePasarCasheaAOrden(cierre.Vista),
                datos => _ventas.EmitirOrdenCashea(orden.Numero, _usuarioId, clave: clave, diferencia: cierre.Diferencia,
                    contingencia: datos));
            if (!_dialogos.MostrarEditor(papel))
                return null;
            if (papel.UsarOde)
            {
                var borradorOde = cierre.Vista.Clonar();
                borradorOde.Tipo = TipoDocumentoVenta.OrdenEntrega;
                _ventas.Preparar(borradorOde);
                var resumenOde = new CierreVentaEditorViewModel(borradorOde, _ventas, _dialogos);
                return _dialogos.MostrarEditor(resumenOde) ? RegistrarOde(orden, resumenOde, clave) : null;
            }
            if (papel.Registrada is not { } registrada)
                return null;
            factura = registrada;
        }

        VentasViewModel.AtenderSalidaDocumento(factura, cierre, _ventas.Emisor, _dialogos);
        return factura;
    }

    private Venta RegistrarOde(OrdenCashea orden, CierreVentaEditorViewModel cierre, string clave)
    {
        var venta = _ventas.RegistrarOdeCasheaPendiente(orden, _usuarioId, clave);
        VentasViewModel.AtenderSalidaDocumento(venta, cierre, _ventas.Emisor, _dialogos);
        return venta;
    }

    protected override bool Validar(out string? error)
    {
        if (Seleccionada is not { } orden)
        {
            error = "No hay órdenes Cashea pendientes.";
            return false;
        }
        if (PideConfirmacion && !Confirmacion)
        {
            error = "Marque la confirmación después de hacer la verificación.";
            return false;
        }

        error = null;
        try
        {
            switch (orden.Estado)
            {
                case EstadoOrdenCashea.InicialConfirmada:
                    var cierre = new CierreVentaEditorViewModel(_ventas.VistaPendienteCashea(orden), _ventas, _dialogos);
                    if (!_dialogos.MostrarEditor(cierre))
                        return false;
                    var clave = TomarClave?.Invoke() ?? "";
                    if (cierre.Vista.EsOrdenEntrega)
                        Emitida = RegistrarOde(orden, cierre, clave);
                    else
                        Emitida = Facturar(orden, cierre, clave);
                    if (Emitida is null)
                        return false;
                    break;
                case EstadoOrdenCashea.EmisionPorRevisar:
                    _ventas.RevisarEmisionCashea(orden.Id);
                    break;
                case EstadoOrdenCashea.FacturaPorVincular:
                    if (!_dialogos.MostrarEditor(new ConfirmacionVinculoCasheaViewModel(orden.Numero, orden.NumeroFiscal)))
                        return false;
                    _ventas.ConfirmarVinculoCashea(orden.Id);
                    break;
            }
            return true;
        }
        catch (InvalidOperationException ex)
        {
            error = ex.Message;
            return false;
        }
    }
}

public sealed class ConfirmacionVinculoCasheaViewModel(string orden, string numeroFiscal) : CrudEditorViewModelBase
{
    public override string Titulo => "Confirmar vínculo Cashea";
    public override string TextoAccion => "Aceptar";
    public string Orden { get; } = orden;
    public string NumeroFiscal { get; } = numeroFiscal;

    protected override bool Validar(out string? error)
    {
        error = null;
        return true;
    }
}
