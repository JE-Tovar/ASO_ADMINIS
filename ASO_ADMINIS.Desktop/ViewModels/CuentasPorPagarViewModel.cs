using System;
using System.Windows.Input;
using ASO_ADMINIS.Desktop.Configuration;
using ASO_ADMINIS.Desktop.Models;
using ASO_ADMINIS.Desktop.Navigation;
using ASO_ADMINIS.Desktop.Services;

namespace ASO_ADMINIS.Desktop.ViewModels;

/// <summary>
/// Facturas de compra pendientes de pago. Sub-listado de Finanzas · Cuentas por Pagar; el
/// encabezado y el conmutador los pone <see cref="CuentasPorPagarViewModel"/>.
/// </summary>
public sealed class FacturasProveedorCrudViewModel : CrudViewModelBase<FacturaProveedor, int>
{
    private const string FiltroTodas = "Todas";

    private readonly IProveedorDataSource _proveedores;
    private readonly IServicioDialogo _dialogos;
    private readonly ISesionActual _sesionActual;
    private readonly CuentasPorPagarService _servicio;
    private readonly BancoService _banco;

    private string _filtroEstado = FiltroTodas;

    public FacturasProveedorCrudViewModel(IFacturaProveedorDataSource facturas,
                                          IProveedorDataSource proveedores,
                                          IServicioDialogo dialogos,
                                          ISesionActual sesion)
        : base(facturas, dialogos, sesion)
    {
        _proveedores = proveedores;
        _dialogos = dialogos;
        _sesionActual = sesion;
        _banco = new BancoService(DataSourceFactory.CrearMovimientosBanco(),
                                  DataSourceFactory.CrearCuentasBancarias(), sesion);
        _servicio = new CuentasPorPagarService(facturas, _banco, sesion, DataSourceFactory.CrearTasasCambio(),
            DataSourceFactory.CrearAbonosProveedor());

        CambiarFiltroEstadoCommand = new RelayCommand<string>(filtro =>
        {
            _filtroEstado = filtro;
            ItemsView.Refresh();
        });

        RegistrarPagoCommand = new RelayCommand(RegistrarPago,
            () => SelectedItem is { } f && _servicio.PuedeRegistrarPago(f) && _sesionActual.Puede("Finanzas.Pagar"));

        AnularCommand = new RelayCommand(Anular,
            () => SelectedItem is { } f && _servicio.PuedeAnular(f) && _sesionActual.Puede("Finanzas.Anular"));
        HistorialCommand = new RelayCommand(VerHistorial, () => SelectedItem is not null);
    }

    public ICommand CambiarFiltroEstadoCommand { get; }
    public ICommand RegistrarPagoCommand { get; }
    public ICommand AnularCommand { get; }
    public ICommand HistorialCommand { get; }

    /// <summary>Estado de la deuda, visible sin ir al dashboard del módulo.</summary>
    public string ResumenDeuda
    {
        get
        {
            var saldos = _servicio.Saldos();
            return $"Por pagar {ImportesPorMoneda.Texto(saldos)}{ImportesPorMoneda.ReferenciaTexto(saldos, _servicio.Tasa(DateTime.Today))}" +
                $" · vencido {ImportesPorMoneda.Texto(_servicio.Saldos(soloVencidos: true))}";
        }
    }

    protected override string ModuloPermiso => "FacturasProveedor";

    protected override bool CoincideBusqueda(FacturaProveedor item, string texto) =>
        item.ProveedorNombre.Contains(texto, StringComparison.OrdinalIgnoreCase)
        || item.NumeroDocumento.Contains(texto, StringComparison.OrdinalIgnoreCase)
        || item.Descripcion.Contains(texto, StringComparison.OrdinalIgnoreCase);

    protected override bool PasaFiltroExtra(FacturaProveedor item) => _filtroEstado switch
    {
        "Pendientes" => item.Estado == EstadoFacturaProveedor.Pendiente,
        "Vencidas" => item.EstaVencida,
        "Pagadas" => item.Estado == EstadoFacturaProveedor.Pagada,
        "Anuladas" => item.Estado == EstadoFacturaProveedor.Anulada,
        _ => true
    };

    protected override bool PuedeEditar(FacturaProveedor item) => _servicio.PuedeEditar(item);

    /// <summary>Doble clic en una fila que no se edita: su ficha de solo lectura.</summary>
    protected override CrudEditorViewModelBase? CrearDetalle(FacturaProveedor item) => new FacturaProveedorDetalleViewModel(item);

    protected override bool PuedeEliminar(FacturaProveedor item) => _servicio.PuedeEliminar(item);

    protected override void Editar()
    {
        if (SelectedItem is not { } factura)
            return;
        var editor = CrearEditor(factura);
        if (_dialogos.MostrarEditor(editor))
            Intentar("No se pudo editar la factura", () => _servicio.Actualizar(editor.ObtenerResultado()));
    }

    protected override void Eliminar()
    {
        if (SelectedItem is { } factura && _dialogos.Confirmar("Eliminar factura", MensajeConfirmarEliminar(factura)))
            Intentar("No se pudo eliminar la factura", () => _servicio.Eliminar(factura.Id));
    }

    private void VerHistorial()
    {
        if (SelectedItem is { } factura)
            _dialogos.MostrarEditor(new HistorialAbonosProveedorViewModel(factura, _servicio, _dialogos, _sesionActual));
    }

    protected override FacturaProveedor CrearNuevo() => new()
    {
        FechaEmision = DateTime.Today,
        FechaVencimiento = DateTime.Today.AddDays(30),
        Estado = EstadoFacturaProveedor.Pendiente,
        CreadoPorId = _sesionActual.UsuarioActual?.Id ?? 0,
        FechaCreacion = DateTime.Now
    };

    protected override CrudEditorViewModelBase<FacturaProveedor> CrearEditor(FacturaProveedor item) =>
        new FacturaProveedorEditorViewModel(item, _proveedores, _servicio);

    /// <summary>
    /// Pregunta de qué cuenta salió el dinero y lo anota en el libro de banco, además de dar la
    /// factura por pagada. Ver <see cref="CuentasPorCobrarViewModel"/> para por qué sustituyó al
    /// Confirmar de sí/no que había antes.
    /// </summary>
    private void RegistrarPago()
    {
        if (SelectedItem is not { } factura)
            return;

        var vieneDeAlmacen = factura.MonedaDeuda is null &&
            DataSourceFactory.CrearEntradasInventario().GetByFacturaProveedor(factura.Id).Any();
        var editor = new AbonoProveedorEditorViewModel(factura, _banco.CuentasActivas(), _servicio.Tasa, vieneDeAlmacen);

        if (!_dialogos.MostrarEditor(editor))
            return;

        Aplicar(() => _servicio.RegistrarAbono(factura.Id, editor.Asiento, editor.MontoValor, editor.Saldar,
            editor.Moneda?.Valor, _sesionActual.UsuarioActual?.Id ?? 0, factura.Saldo, editor.CotizacionConfirmada));
    }

    private void Anular()
    {
        if (SelectedItem is not { } factura)
            return;

        var editor = new MotivoEditorViewModel(
            $"Anular factura {factura.NumeroDocumento}",
            $"{factura.ProveedorNombre} — {factura.Descripcion} — {factura.MontoTexto}",
            "Motivo de la anulación",
            "Indique el motivo de la anulación.");

        if (!_dialogos.MostrarEditor(editor))
            return;

        Aplicar(() => _servicio.Anular(factura, editor.Motivo));
    }

    /// <summary>
    /// La lista la repuebla la recarga que dispara la escritura del servicio; aquí solo se
    /// apunta qué factura dejar seleccionada.
    /// </summary>
    private void Aplicar(Func<FacturaProveedor> transicion)
    {
        try
        {
            SeleccionarTrasRecargar(transicion().Id);
        }
        catch (InvalidOperationException ex)
        {
            _dialogos.Informar("No se pudo completar la operación", ex.Message);
        }
    }
}

/// <summary>
/// Finanzas · Cuentas por Pagar: las facturas de compra pendientes de pago. El maestro de
/// proveedores vive aparte, en Finanzas · Proveedores (<see cref="ProveedoresViewModel"/>).
/// </summary>
public sealed class CuentasPorPagarViewModel : PantallaViewModelBase
{
    public CuentasPorPagarViewModel(Modulo modulo, Submodulo submodulo)
        : this(modulo, submodulo, new ServicioDialogo(), SesionActual.Instancia)
    {
    }

    private CuentasPorPagarViewModel(Modulo modulo,
                                     Submodulo submodulo,
                                     IServicioDialogo dialogos,
                                     ISesionActual sesion)
        : base(modulo, submodulo)
    {
        Facturas = new FacturasProveedorCrudViewModel(
            DataSourceFactory.CrearFacturasProveedor(), DataSourceFactory.CrearProveedores(),
            dialogos, sesion);
    }

    public FacturasProveedorCrudViewModel Facturas { get; }

    public override void Recargar() => Facturas.Recargar();
}
