using System.Windows.Input;
using ASO_ADMINIS.Desktop.BD;
using ASO_ADMINIS.Desktop.Configuration;
using ASO_ADMINIS.Desktop.Models;
using ASO_ADMINIS.Desktop.Navigation;
using ASO_ADMINIS.Desktop.Services;
using ASO_ADMINIS.Desktop.Services.Fiscal;

namespace ASO_ADMINIS.Desktop.ViewModels;

/// <summary>
/// Ventas · Registro: los documentos fiscales de venta (facturas, notas de crédito y de débito)
/// y su emisión.
///
/// Las filas no se editan, no se borran y no se anulan: un documento fiscal es inalterable y se
/// corrige con una nota. Todo pasa por <see cref="VentasService"/>, que habla con el emisor
/// fiscal y mueve el almacén.
///
/// Si el emisor no responde al emitir una factura, quien tenga permiso de contingencia puede
/// registrarla con los números de un formato de papel; queda "Por transmitir" hasta que
/// <see cref="TransmitirCommand"/> la envíe.
/// </summary>
public sealed class VentasViewModel : PantallaCrudViewModel<Venta, int>
{
    private readonly IServicioDialogo _dialogos;
    private readonly ISesionActual _sesionActual;
    private readonly InventarioService _inventario;
    private readonly VentasService _servicio;
    private readonly TasaCambioService _tasaCambio;
    private readonly IClienteDataSource _clientes;
    private readonly ClientesService _servicioClientes;
    private readonly RetencionesService _retenciones;
    private readonly OperacionesVentaService _operaciones;

    private string _filtro = "Todos";

    public VentasViewModel(Modulo modulo, Submodulo submodulo)
        : this(modulo, submodulo, DataSourceFactory.CrearVentas(), new ServicioDialogo(), SesionActual.Instancia)
    {
    }

    internal VentasViewModel(Modulo modulo,
                            Submodulo submodulo,
                            IVentaDataSource ventas,
                            IServicioDialogo dialogos,
                            ISesionActual sesion,
                            IEmisorFiscal? emisor = null)
        : base(modulo, submodulo, ventas, dialogos, sesion)
    {
        _dialogos = dialogos;
        _sesionActual = sesion;
        _operaciones = DataSourceFactory.CrearOperacionesVenta(sesion);
        _clientes = DataSourceFactory.CrearClientes();
        var cuentasPorCobrar = DataSourceFactory.CrearServicioCuentasPorCobrar(sesion);
        _retenciones = new RetencionesService(DataSourceFactory.CrearRetencionesIva(), sesion, cuentasPorCobrar);

        var articulos = DataSourceFactory.CrearArticulos();
        _inventario = new InventarioService(articulos,
                                            DataSourceFactory.CrearEntradasInventario(),
                                            DataSourceFactory.CrearSalidasInventario());

        _servicioClientes = new ClientesService(_clientes, sesion);
        var turnos = new TurnosService(DataSourceFactory.CrearTurnos(), ventas, sesion,
                                       DataSourceFactory.CrearCobrosCliente());
        _servicio = new VentasService(ventas, articulos, DataSourceFactory.CrearSalidasInventario(),
                                      DataSourceFactory.CrearEntradasInventario(), _inventario, sesion,
                                      emisor ?? DataSourceFactory.CrearEmisorFiscal(),
                                      turno: turnos.TurnoParaFacturar,
                                      clientes: _servicioClientes,
                                      rangos: DataSourceFactory.CrearRangosContingencia(),
                                      cuentasPorCobrar: cuentasPorCobrar,
                                      reglas: DataSourceFactory.CrearReglasDescuentoPago(),
                                      leerOrganizacion: DataSourceFactory.CrearOrganizaciones().GetById,
                                      ordenesCashea: new SqlOrdenCasheaDataSource(),
                                      jornadas: DataSourceFactory.CrearJornadasCaja());

        _tasaCambio = new TasaCambioService(
            DataSourceFactory.CrearTasasCambio(), DataSourceFactory.CrearProveedorTasaCambio());

        CambiarFiltroCommand = new RelayCommand<string>(filtro =>
        {
            _filtro = filtro;
            ItemsView.Refresh();
        });

        NotaCreditoCommand = new RelayCommand(() => EmitirNota(TipoDocumentoVenta.NotaCredito),
            () => _servicio.PuedeEmitirNota(SelectedItem) && _sesionActual.Puede(Permisos.Ventas.NotaCredito));

        NotaDebitoCommand = new RelayCommand(() => EmitirNota(TipoDocumentoVenta.NotaDebito),
            () => _servicio.PuedeEmitirNota(SelectedItem) && _sesionActual.Puede(Permisos.Ventas.NotaDebito));

        RetencionCommand = new RelayCommand(RegistrarRetencion,
            () => _retenciones.PuedeRegistrar(SelectedItem) && _sesionActual.Puede(Permisos.Ventas.Retenciones));

        TransmitirCommand = new RelayCommand(Transmitir,
            () => _sesionActual.Puede(Permisos.Ventas.Contingencia) && Items.Any(v => v.Estado == EstadoVenta.PendienteTransmitir));
        ReembolsosCommand = new RelayCommand(AbrirReembolsos,
            () => SelectedItem is { Tipo: TipoDocumentoVenta.NotaCredito, Vigente: true } && _operaciones.PuedeReembolsar);
        OrdenesCasheaCommand = new RelayCommand(() => MostrarOrdenesCashea(),
            () => _sesionActual.Puede(Permisos.Ventas.Crear));
    }

    public ICommand CambiarFiltroCommand { get; }
    public ICommand NotaCreditoCommand { get; }
    public ICommand NotaDebitoCommand { get; }
    public ICommand TransmitirCommand { get; }
    public ICommand RetencionCommand { get; }
    public ICommand ReembolsosCommand { get; }
    public ICommand OrdenesCasheaCommand { get; }

    private void MostrarOrdenesCashea(int? facturaId = null)
    {
        var usuario = _sesionActual.UsuarioActual?.Id ?? 0;
        while (true)
        {
            var editor = new OrdenesCasheaViewModel(_servicio, usuario, facturaId, _dialogos);
            if (!_dialogos.MostrarEditor(editor) || editor.Emitida is not { } factura)
                return;
            SeleccionarTrasRecargar(factura.Id);
            facturaId = factura.Id;
        }
    }

    private void AbrirReembolsos()
    {
        if (SelectedItem is not { } nota)
            return;
        try { _dialogos.MostrarEditor(new ReembolsosDetalleViewModel(nota, _operaciones, _dialogos)); }
        catch (InvalidOperationException ex) { _dialogos.Informar("Reembolsos", ex.Message); }
    }

    public string EmisorTexto => _servicio.Emisor.EsFiscal
        ? $"Emisor: {_servicio.Emisor.Nombre}"
        : $"Emisor: {_servicio.Emisor.Nombre} (sin valor fiscal)";

    public int Pendientes => Items.Count(v => v.Estado == EstadoVenta.PendienteTransmitir);

    public string PendientesTexto => Pendientes == 0
        ? string.Empty
        : $"{Pendientes} documento(s) de contingencia por transmitir";

    public string Resumen
    {
        get
        {
            var hoy = DateTime.Today;
            var delMes = Items.Where(v => EsDeCajaVisible(v) && v.Vigente && !v.EsHistorico
                                          && v.Fecha.Year == hoy.Year && v.Fecha.Month == hoy.Month).ToList();
            var ordenes = delMes.Count(v => v.EsOrdenEntrega);
            var textoOrdenes = ordenes > 0 ? $" · {ordenes} órdenes de entrega" : string.Empty;
            return $"Este mes: Bs. {delMes.Sum(v => v.Signo * v.Total):N2} " +
                   $"({delMes.Count(v => v.Tipo == TipoDocumentoVenta.Factura)} facturas{textoOrdenes})";
        }
    }

    protected override string ModuloPermiso => "Ventas";

    protected override bool CoincideBusqueda(Venta item, string texto) =>
        item.Numero.Contains(texto, StringComparison.OrdinalIgnoreCase)
        || item.NumeroFiscal.Contains(texto, StringComparison.OrdinalIgnoreCase)
        || item.NumeroControl.Contains(texto, StringComparison.OrdinalIgnoreCase)
        || item.ClienteRif.Contains(texto, StringComparison.OrdinalIgnoreCase)
        || item.ClienteNombre.Contains(texto, StringComparison.OrdinalIgnoreCase)
        || item.Lineas.Any(l => l.Descripcion.Contains(texto, StringComparison.OrdinalIgnoreCase)
                                || l.Codigo.Contains(texto, StringComparison.OrdinalIgnoreCase))
        || item.MetodoPagoTexto.Contains(texto, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Sin <see cref="Permisos.Ventas.VerTodasLasCajas"/> (el Cajero) solo se ven los documentos
    /// de la caja propia. Se filtra en la vista, no en la consulta: el libro y los reportes, que
    /// sí necesitan todo, leen la misma fuente.
    ///
    /// Usa <see cref="CrudViewModelBase{T, TId}.Sesion"/> y no <c>_sesionActual</c>: el filtro
    /// corre dentro del constructor base, cuando ese campo todavía no está asignado.
    /// </summary>
    private bool EsDeCajaVisible(Venta item) =>
        Sesion.Puede(Permisos.Ventas.VerTodasLasCajas)
        || (Sesion.CajaActual is { } caja && item.CajaId == caja.Id);

    protected override bool PasaFiltroExtra(Venta item) => EsDeCajaVisible(item) && _filtro switch
    {
        "Facturas" => item.Tipo == TipoDocumentoVenta.Factura && !item.EsHistorico,
        "Órdenes de entrega" => item.EsOrdenEntrega,
        "Notas de crédito" => item.Tipo == TipoDocumentoVenta.NotaCredito,
        "Notas de débito" => item.Tipo == TipoDocumentoVenta.NotaDebito,
        "Por transmitir" => item.Estado == EstadoVenta.PendienteTransmitir,
        "Histórico" => item.EsHistorico,
        _ => true
    };

    protected override bool PuedeEditar(Venta item) => false;

    /// <summary>Doble clic en una fila que no se edita: su ficha de solo lectura.</summary>
    protected override CrudEditorViewModelBase? CrearDetalle(Venta item) => new VentaDetalleViewModel(item);
    protected override bool PuedeEliminar(Venta item) => false;

    protected override Venta CrearNuevo() => new() { Tipo = TipoDocumentoVenta.Factura };

    /// <summary>
    /// Artículos, existencia y clientes se leen frescos en cada apertura del editor, no se
    /// cachean: mismo criterio que <c>SalidasViewModel.CrearEditor</c>.
    /// </summary>
    protected override CrudEditorViewModelBase<Venta> CrearEditor(Venta item) =>
        new VentaEditorViewModel(item, _inventario.ParaVender(), _servicioClientes,
                                 _servicio, _tasaCambio.Actual()?.Valor, FormatoEtiqueta.Vigente(), _dialogos,
                                 () => DataSourceFactory.CrearRecetas(_sesionActual).Listar(soloActivas: true));

    protected override void Agregar()
    {
        if (!_servicio.PuedeFacturar(out var error))
        {
            _dialogos.Informar("No se puede registrar la venta todavía", error!);
            return;
        }

        var seleccion = new TipoVentaEditorViewModel();
        if (!_dialogos.MostrarEditor(seleccion))
            return;

        var nuevo = CrearNuevo();
        nuevo.Tipo = seleccion.Tipo;
        var editor = (VentaEditorViewModel)CrearEditor(nuevo);
        while (_dialogos.MostrarEditor(editor))
        {
            if (RegistrarDesdeEditor(editor))
                break;
        }
    }

    private bool RegistrarDesdeEditor(VentaEditorViewModel editor)
    {
        var borrador = editor.ObtenerResultado();
        var usuario = _sesionActual.UsuarioActual?.Id ?? 0;
        var esCashea = borrador.Pagos.Any(p => p.Metodo == MetodoPago.Cashea);
        int? facturaCashea = null;

        try
        {
            var emitida = borrador.EsOrdenEntrega
                ? _servicio.RegistrarOrdenEntrega(borrador, usuario)
                : _servicio.EmitirFactura(borrador, usuario);
            SeleccionarTrasRecargar(emitida.Id);
            Recargar();
            if (esCashea)
                facturaCashea = emitida.Id;
        }
        catch (PrecioRecetaCambioException ex) when (!esCashea)
        {
            editor.RefrescarArticulosRecetas();
            _dialogos.Informar("Revise el nuevo total de la receta", ex.Message);
            return false;
        }
        catch (InvalidOperationException ex) when (!esCashea && !borrador.EsOrdenEntrega && ex.InnerException is EmisorFiscalException
                                                   && _sesionActual.Puede(Permisos.Ventas.Contingencia))
        {
            OfrecerContingencia(borrador, ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            _dialogos.Informar(borrador.EsOrdenEntrega
                ? "No se pudo registrar la orden de entrega" : "No se pudo emitir la factura",
                esCashea ? $"{ex.Message}\n\nLa inicial permanece registrada. Revise el estado en Órdenes Cashea." : ex.Message);
        }
        catch (Exception ex) when (borrador.EsOrdenEntrega &&
            ex is Microsoft.EntityFrameworkCore.DbUpdateException or Microsoft.Data.SqlClient.SqlException)
        {
            Registro.Error(ex, "Error al guardar la orden de entrega");
            _dialogos.Informar("No se pudo registrar la orden de entrega",
                "Ocurrió un error al guardar la venta. Vuelva a consultar el registro antes de reintentar.");
        }
        if (facturaCashea is { } facturaId)
            MostrarOrdenesCashea(facturaId);
        return true;
    }

    private void OfrecerContingencia(Venta borrador, string error)
    {
        var editor = new ContingenciaEditorViewModel(error, _servicio.SugerenciaContingencia());
        if (!_dialogos.MostrarEditor(editor))
            return;

        Aplicar(() => _servicio.RegistrarEnContingencia(borrador, editor.NumeroDocumento, editor.NumeroControl,
                                                         _sesionActual.UsuarioActual?.Id ?? 0));
    }

    private void EmitirNota(TipoDocumentoVenta tipo)
    {
        if (SelectedItem is not { } factura)
            return;

        var disponible = tipo == TipoDocumentoVenta.NotaCredito ? _servicio.DisponibleParaDevolver(factura) : null;
        if (disponible is not null && disponible.Values.All(v => v <= 0))
        {
            _dialogos.Informar("Nada por devolver", "Las notas de crédito previas ya devolvieron todo lo facturado.");
            return;
        }

        var editor = new NotaFiscalEditorViewModel(factura, tipo, disponible,
            tipo == TipoDocumentoVenta.NotaCredito ? _servicio.DevolucionesPorRenglon(factura) : null);
        if (!_dialogos.MostrarEditor(editor))
            return;

        var usuario = _sesionActual.UsuarioActual?.Id ?? 0;
        Aplicar(() => tipo == TipoDocumentoVenta.NotaCredito
            ? _servicio.EmitirNotaCredito(factura, editor.DevolucionesElegidas, editor.Motivo, usuario)
            : _servicio.EmitirNotaDebito(factura, editor.CargosElegidos, editor.Motivo, usuario));
    }

    private void RegistrarRetencion()
    {
        if (SelectedItem is not { } factura)
            return;

        if (_retenciones.DeLaFactura(factura.Id) is { } existente)
        {
            _dialogos.Informar("Retención ya registrada",
                $"Comprobante {existente.NumeroComprobante} del {existente.FechaTexto}: Bs. {existente.MontoTexto} ({existente.Porcentaje:0} %).");
            return;
        }

        var editor = new RetencionEditorViewModel(factura);
        if (!_dialogos.MostrarEditor(editor))
            return;

        try
        {
            var r = _retenciones.Registrar(factura, editor.NumeroComprobante, editor.Fecha, editor.Porcentaje,
                                           _sesionActual.UsuarioActual?.Id ?? 0);
            _dialogos.Informar("Retención registrada",
                $"Comprobante {r.NumeroComprobante}: Bs. {r.MontoTexto}. Figurará en el libro de ventas.");
        }
        catch (InvalidOperationException ex)
        {
            _dialogos.Informar("No se pudo registrar la retención", ex.Message);
        }
    }

    private void Transmitir()
    {
        try
        {
            var enviados = _servicio.TransmitirPendientes();
            Recargar();
            _dialogos.Informar("Contingencia", $"Se transmitieron {enviados} documento(s) al emisor fiscal.");
        }
        catch (EmisorFiscalException ex)
        {
            Recargar();
            _dialogos.Informar("No se pudo transmitir", ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            _dialogos.Informar("No se pudo transmitir", ex.Message);
        }
    }

    private void Aplicar(Func<Venta> transicion)
    {
        try
        {
            SeleccionarTrasRecargar(transicion().Id);
            Recargar();
        }
        catch (InvalidOperationException ex)
        {
            _dialogos.Informar("No se pudo completar la operación", ex.Message);
        }
    }
}
