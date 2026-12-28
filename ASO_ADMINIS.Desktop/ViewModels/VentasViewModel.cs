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

    private string _filtro = "Hoy";
    private PaginaRegistroVentas _pagina = new([], 0, 1);
    private ResumenRegistroVentas _resumenRegistro = new(0m, 0, 0, 0, false, false);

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
        : base(modulo, submodulo, ventas, dialogos, sesion, cargarListadoCompleto: false)
    {
        _dialogos = dialogos;
        _documentosVentas = ventas;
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

        NotaCreditoCommand = new RelayCommand(() => EmitirNota(TipoDocumentoVenta.NotaCredito),
            () => _servicio.PuedeEmitirNota(SelectedItem) && _sesionActual.Puede(Permisos.Ventas.NotaCredito));

        NotaDebitoCommand = new RelayCommand(() => EmitirNota(TipoDocumentoVenta.NotaDebito),
            () => _servicio.PuedeEmitirNota(SelectedItem) && _sesionActual.Puede(Permisos.Ventas.NotaDebito));

        RetencionCommand = new RelayCommand(RegistrarRetencion,
            () => _retenciones.PuedeRegistrar(SelectedItem) && _sesionActual.Puede(Permisos.Ventas.Retenciones));

        TransmitirCommand = new RelayCommand(Transmitir,
            () => _servicio.Emisor.PermiteReportarContingencia && _sesionActual.Puede(Permisos.Ventas.Contingencia) && Pendientes > 0);
        ExpedienteContingenciaCommand = new RelayCommand(AbrirExpedienteContingencia,
            () => _servicio.PuedeContingencia && SelectedItem is { EnContingencia: true, Estado: EstadoVenta.PendienteTransmitir });
        ExportarContingenciaCommand = new RelayCommand(ExportarContingencia,
            () => _servicio.PuedeContingencia && _resumenRegistro.HayContingencias);
        ReembolsosCommand = new RelayCommand(AbrirReembolsos,
            () => SelectedItem is { Tipo: TipoDocumentoVenta.NotaCredito, Vigente: true } && _operaciones.PuedeReembolsar);
        OrdenesCasheaCommand = new RelayCommand(() => MostrarOrdenesCashea(),
            () => _sesionActual.Puede(Permisos.Ventas.Crear));

        PaginaAnteriorCommand = new RelayCommand(() => CargarPagina(_pagina.Numero - 1), () => _pagina.Numero > 1);
        PaginaSiguienteCommand = new RelayCommand(() => CargarPagina(_pagina.Numero + 1), () => _pagina.Numero < _pagina.Ultima);
        Recargar();
    }

    private readonly IVentaDataSource _documentosVentas;

    public string Filtro
    {
        get => _filtro;
        set
        {
            if (!string.IsNullOrEmpty(value) && SetProperty(ref _filtro, value))
                CargarPagina(1);
        }
    }

    public ICommand PaginaAnteriorCommand { get; }
    public ICommand PaginaSiguienteCommand { get; }
    public string RangoPaginaTexto => _pagina.Total == 0 ? string.Empty :
        $"{(_pagina.Numero - 1) * PaginaRegistroVentas.Tamano + 1}–{(_pagina.Numero - 1) * PaginaRegistroVentas.Tamano + Items.Count} de {_pagina.Total:N0}";

    public ICommand NotaCreditoCommand { get; }
    public ICommand NotaDebitoCommand { get; }
    public ICommand TransmitirCommand { get; }
    public ICommand RetencionCommand { get; }
    public ICommand ExpedienteContingenciaCommand { get; }
    public ICommand ExportarContingenciaCommand { get; }

    private void AbrirExpedienteContingencia()
    {
        if (SelectedItem is not { } documento)
            return;
        var expediente = new ExpedienteContingenciaEditorViewModel(documento, _servicio);
        if (_dialogos.MostrarEditor(expediente))
        {
            SeleccionarTrasRecargar(documento.Id);
            Recargar();
        }
    }

    private void ExportarContingencia()
    {
        var selector = new Microsoft.Win32.SaveFileDialog
        {
            FileName = "relacion-de-contingencia.csv", Filter = "Relación CSV (*.csv)|*.csv"
        };
        if (selector.ShowDialog() != true)
            return;
        try { _servicio.ExportarContingencia(selector.FileName); }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or InvalidOperationException)
        { _dialogos.Informar("Relación de contingencia", ex.Message); }
    }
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
            Recargar();
            if (factura.EsOrdenEntrega)
                return;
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

    public string EmisorTexto => _servicio.Emisor.Nombre;

    public int Pendientes => _resumenRegistro.Pendientes;

    public string PendientesTexto => Pendientes == 0
        ? string.Empty
        : $"{Pendientes} documento(s) de contingencia por reportar" +
          (_resumenRegistro.PlazoProximo ? " · Hay plazos de reporte que vencen hoy o están vencidos" : string.Empty);

    public string Resumen
    {
        get
        {
            var ordenes = _resumenRegistro.OrdenesMes;
            var textoOrdenes = ordenes > 0 ? $" · {ordenes} órdenes de entrega" : string.Empty;
            return $"Este mes: Bs. {_resumenRegistro.TotalMes:N2} ({_resumenRegistro.FacturasMes} facturas{textoOrdenes})";
        }
    }

    private AmbitoRegistroVentas AmbitoRegistro =>
        new(Sesion.Puede(Permisos.Ventas.VerTodasLasCajas), Sesion.CajaActual?.Id);

    public override void Recargar()
    {
        var solicitada = ConsumirSeleccionSolicitada() as int?;
        var seleccion = solicitada ?? SelectedItem?.Id;
        var hoy = DateTime.Today;
        var ambito = AmbitoRegistro;
        _resumenRegistro = _documentosVentas.ResumirRegistro(ambito, hoy);
        CargarPagina(_pagina.Numero, new(ambito, Filtro, TextoBusqueda ?? string.Empty, hoy), seleccion, solicitada);
    }

    protected override void AlCambiarBusqueda() => CargarPagina(1);

    private void CargarPagina(int numero) =>
        CargarPagina(numero, new(AmbitoRegistro, Filtro, TextoBusqueda ?? string.Empty, DateTime.Today));

    private void CargarPagina(int numero, FiltroRegistroVentas filtro, int? seleccion = null, int? ubicar = null)
    {
        _pagina = _documentosVentas.ConsultarRegistro(filtro, numero, ubicar);
        CargarItems(_pagina.Documentos, seleccion);
        CommandManager.InvalidateRequerySuggested();
    }

    protected override string ModuloPermiso => "Ventas";

    protected override bool CoincideBusqueda(Venta item, string texto) => true; // Se filtra antes de consultar la página.

    protected override bool PuedeEditar(Venta item) => false;

    /// <summary>Doble clic en una fila que no se edita: su ficha de solo lectura.</summary>
    protected override CrudEditorViewModelBase? CrearDetalle(Venta item) => new VentaDetalleViewModel(item, _documentosVentas);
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
        var borrador = editor.VentaConfirmada!;
        var usuario = _sesionActual.UsuarioActual?.Id ?? 0;
        var esCashea = borrador.Pagos.Any(p => p.Metodo == MetodoPago.Cashea);
        Venta guardada;
        try
        {
            guardada = borrador.EsOrdenEntrega
                ? _servicio.RegistrarOrdenEntrega(borrador, usuario)
                : _servicio.EmitirFactura(borrador, usuario);
        }
        catch (InvalidOperationException ex) when (!esCashea && ex is PrecioRecetaCambioException or ImporteCierreCambioException)
        {
            editor.RefrescarArticulosRecetas();
            _dialogos.Informar("Revise el nuevo total", ex.Message);
            return false;
        }
        catch (InvalidOperationException ex) when (!borrador.EsOrdenEntrega && ex.InnerException is EmisorFiscalException)
        {
            var papel = new ContingenciaEditorViewModel(ex.Message, borrador, _servicio,
                permitirOde: editor.PuedeCambiarAOrdenEntrega,
                datos => _servicio.RegistrarEnContingencia(borrador, datos, usuario));
            if (!_dialogos.MostrarEditor(papel))
                return papel.PapelEmitido || papel.IntentoCaptura;
            if (papel.UsarOde && editor.CambiarAOrdenEntrega())
                return false;
            if (papel.Registrada is not { } registrada)
                return false;
            guardada = registrada;
        }
        catch (InvalidOperationException ex)
        {
            _dialogos.Informar("No se pudo cerrar la venta", esCashea
                ? $"{ex.Message}\n\nLa inicial sigue registrada en Órdenes Cashea." : ex.Message);
            return ex is EmitidoSinGuardarException;
        }
        catch (Exception ex) when (ex is Microsoft.EntityFrameworkCore.DbUpdateException or Microsoft.Data.SqlClient.SqlException)
        {
            Registro.Error(ex, "Error al guardar la venta");
            _dialogos.Informar("No se pudo confirmar el registro",
                "Ocurrió un error al guardar. Consulte Ventas antes de reintentar.");
            return true;
        }

        SeleccionarTrasRecargar(guardada.Id);
        Recargar();
        AtenderSalidaDocumento(guardada, editor.CierreConfirmado!, _servicio.Emisor, _dialogos);
        if (esCashea && !guardada.EsOrdenEntrega)
            MostrarOrdenesCashea(guardada.Id);
        return true;
    }

    internal static void AtenderSalidaDocumento(Venta venta, CierreVentaEditorViewModel cierre,
        IEmisorFiscal emisor, IServicioDialogo dialogos)
    {
        if (venta.EsOrdenEntrega)
        {
            if (cierre.AccionOde == AccionComprobanteOde.Ninguna)
                return;
            var detalle = new VentaDetalleViewModel(venta);
            if (cierre.AccionOde == AccionComprobanteOde.Ver)
                dialogos.MostrarEditor(detalle);
            else
                detalle.ImprimirComprobanteCommand.Execute(null);
            return;
        }

        if (!cierre.Imprimir || venta.EnContingencia)
            return;
        try { emisor.ImprimirCopia(venta); }
        catch (EmisorFiscalException ex) { dialogos.Informar("La factura está registrada", ex.Message); }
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
        Venta Emitir(VentasService.DatosContingencia? contingencia = null) => tipo == TipoDocumentoVenta.NotaCredito
            ? _servicio.EmitirNotaCredito(factura, editor.DevolucionesElegidas, editor.Motivo, usuario, contingencia)
            : _servicio.EmitirNotaDebito(factura, editor.CargosElegidos, editor.Motivo, usuario, contingencia);

        Aplicar(() =>
        {
            try { return Emitir(); }
            catch (EmisionFiscalRechazadaException ex) when (_servicio.PuedeContingencia)
            {
                var papel = new ContingenciaEditorViewModel(ex.Message, ex.Documento, _servicio, permitirOde: false,
                    datos => Emitir(datos));
                return _dialogos.MostrarEditor(papel) ? papel.Registrada : null;
            }
        });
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
        catch (EmisionInciertaException ex)
        {
            Recargar();
            _dialogos.Informar("Reporte por verificar",
                $"{ex.Message} Verifique el resultado en el canal fiscal antes de volver a transmitir.");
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

    private void Aplicar(Func<Venta?> transicion)
    {
        try
        {
            if (transicion() is { } venta)
            {
                SeleccionarTrasRecargar(venta.Id);
                Recargar();
            }
        }
        catch (InvalidOperationException ex)
        {
            _dialogos.Informar("No se pudo completar la operación", ex.Message);
        }
    }
}
