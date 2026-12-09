using ASO_ADMINIS.Desktop.BD;
using ASO_ADMINIS.Desktop.Models;
using ASO_ADMINIS.Desktop.Services;

namespace ASO_ADMINIS.Desktop.Configuration;

/// <summary>
/// Punto UNICO de composicion de las fuentes de datos.
///
/// Solo hay un camino: SQL Server via EF Core. La fabrica es el sitio donde los ViewModels
/// resuelven sus dependencias sin conocer la implementacion, y donde se da de alta una
/// entidad nueva.
///
/// Las fuentes Sql son sin estado (abren un <see cref="AsoAdminisDbContext"/> por metodo), asi que
/// se cachean con <c>??=</c> por ahorro, no por correccion: el ambito lo lee el contexto al
/// construirse, no la fuente.
/// </summary>
public static class DataSourceFactory
{
    private static IProveedorDataSource? _proveedores;
    private static IFacturaProveedorDataSource? _facturasProveedor;
    private static ICuentaPorCobrarDataSource? _cuentasPorCobrar;
    private static ICobroClienteDataSource? _cobrosCliente;
    private static IMovimientoCuentaPorCobrarDataSource? _movimientosCuentaPorCobrar;
    private static ICuentaBancariaDataSource? _cuentasBancarias;
    private static IMovimientoBancoDataSource? _movimientosBanco;
    private static IGastoVarioDataSource? _gastosVarios;
    private static IOrganizacionDataSource? _organizaciones;
    private static IUsuarioDataSource? _usuarios;
    private static IPermisoUsuarioDataSource? _permisosUsuario;
    private static IPeticionCambioDataSource? _peticiones;
    private static ITasaCambioDataSource? _tasasCambio;
    private static ITasaCambioProveedor? _proveedorTasaCambio;
    private static IVentaDataSource? _ventas;
    private static IClienteDataSource? _clientes;
    private static Services.Fiscal.IEmisorFiscal? _emisorFiscal;
    private static IRetencionIvaDataSource? _retencionesIva;
    private static ICierreZDataSource? _cierresZ;
    private static ICajaDataSource? _cajas;
    private static ITurnoDataSource? _turnos;
    private static IBitacoraDataSource? _bitacora;
    private static IRespaldoDataSource? _respaldos;
    private static IRangoContingenciaDataSource? _rangosContingencia;
    private static IArticuloDataSource? _articulos;
    private static IEntradaInventarioDataSource? _entradasInventario;
    private static ISalidaInventarioDataSource? _salidasInventario;
    private static IAuthService? _auth;
    private static IAjustesStore? _ajustesStore;

    public static IProveedorDataSource CrearProveedores() =>
        _proveedores ??= new SqlProveedorDataSource();

    public static IFacturaProveedorDataSource CrearFacturasProveedor() =>
        _facturasProveedor ??= new SqlFacturaProveedorDataSource();

    public static ICrudDataSource<AbonoProveedor, int> CrearAbonosProveedor() => new SqlAbonoProveedorDataSource();

    public static ICuentaPorCobrarDataSource CrearCuentasPorCobrar() =>
        _cuentasPorCobrar ??= new SqlCuentaPorCobrarDataSource();

    public static ICobroClienteDataSource CrearCobrosCliente() =>
        _cobrosCliente ??= new SqlCobroClienteDataSource();

    public static IMovimientoCuentaPorCobrarDataSource CrearMovimientosCuentaPorCobrar() =>
        _movimientosCuentaPorCobrar ??= new SqlMovimientoCuentaPorCobrarDataSource();

    public static ICuentaBancariaDataSource CrearCuentasBancarias() =>
        _cuentasBancarias ??= new SqlCuentaBancariaDataSource();

    public static IMovimientoBancoDataSource CrearMovimientosBanco() =>
        _movimientosBanco ??= new SqlMovimientoBancoDataSource();

    public static IGastoVarioDataSource CrearGastosVarios() =>
        _gastosVarios ??= new SqlGastoVarioDataSource();

    public static IOrganizacionDataSource CrearOrganizaciones() =>
        _organizaciones ??= new SqlOrganizacionDataSource();

    public static IUsuarioDataSource CrearUsuarios() =>
        _usuarios ??= new SqlUsuarioDataSource();

    public static IPermisoUsuarioDataSource CrearPermisosUsuario() =>
        _permisosUsuario ??= new SqlPermisoUsuarioDataSource();

    public static IPeticionCambioDataSource CrearPeticiones() =>
        _peticiones ??= new SqlPeticionCambioDataSource();

    public static ITasaCambioDataSource CrearTasasCambio() =>
        _tasasCambio ??= new SqlTasaCambioDataSource();

    public static ITasaCambioProveedor CrearProveedorTasaCambio() =>
        _proveedorTasaCambio ??= new DolarApiTasaCambioProveedor();

    public static IVentaDataSource CrearVentas() =>
        _ventas ??= new SqlVentaDataSource();

    public static IClienteDataSource CrearClientes() =>
        _clientes ??= new SqlClienteDataSource();

    public static IRetencionIvaDataSource CrearRetencionesIva() =>
        _retencionesIva ??= new SqlRetencionIvaDataSource();

    public static ICierreZDataSource CrearCierresZ() =>
        _cierresZ ??= new SqlCierreZDataSource();

    public static ICajaDataSource CrearCajas() =>
        _cajas ??= new SqlCajaDataSource();

    public static ITurnoDataSource CrearTurnos() =>
        _turnos ??= new SqlTurnoDataSource();

    public static IBitacoraDataSource CrearBitacora() =>
        _bitacora ??= new SqlBitacoraDataSource();

    public static IRangoContingenciaDataSource CrearRangosContingencia() =>
        _rangosContingencia ??= new SqlRangoContingenciaDataSource();

    public static IRespaldoDataSource CrearRespaldos() =>
        _respaldos ??= new SqlRespaldoDataSource();

    public static RespaldoService CrearServicioRespaldos() =>
        new(CrearRespaldos(), OpcionesRespaldo.DeConfiguracion());

    public static CuentasPorCobrarService CrearServicioCuentasPorCobrar(ISesionActual? sesion = null)
    {
        sesion ??= SesionActual.Instancia;
        var banco = new BancoService(CrearMovimientosBanco(), CrearCuentasBancarias(), sesion);
        return new CuentasPorCobrarService(CrearCuentasPorCobrar(), CrearCobrosCliente(),
            CrearMovimientosCuentaPorCobrar(), banco, CrearCuentasBancarias(), CrearTurnos(),
            CrearTasasCambio(), CrearOrganizaciones(), sesion, new SqlAplicacionSaldoClienteDataSource(), CrearTesoreria(sesion),
            new SqlCargoClienteDataSource(), new SqlRetencionIslrDataSource(), CrearJornadasCaja());
    }

    public static TesoreriaService CrearTesoreria(ISesionActual sesion) =>
        new(CrearTurnos(), CrearVentas(), CrearCobrosCliente(), new SqlEntregaEfectivoDataSource(),
            new SqlIngresoTesoreriaDataSource(), CrearMovimientosBanco(),
            new BancoService(CrearMovimientosBanco(), CrearCuentasBancarias(), sesion), sesion,
            new SqlAsignacionTurnoPuntoDataSource(), new SqlOrdenCasheaDataSource());

    public static JornadasCaja CrearJornadasCaja() => new(new SqlJornadaCajaDataSource(), CrearTurnos());

    public static ICrudDataSource<ReglaDescuentoPago, int> CrearReglasDescuentoPago() => new SqlReglaDescuentoPagoDataSource();

    public static TurnosService CrearServicioTurnos(ISesionActual sesion) =>
        new(CrearTurnos(), CrearVentas(), sesion, CrearCobrosCliente(), new SqlReembolsoVentaDataSource(), CrearJornadasCaja());

    public static OperacionesVentaService CrearOperacionesVenta(ISesionActual sesion) =>
        new(CrearVentas(), new SqlReembolsoVentaDataSource(), new SqlMovimientoCasheaDataSource(),
            new BancoService(CrearMovimientosBanco(), CrearCuentasBancarias(), sesion), CrearServicioTurnos(sesion),
            CrearServicioCuentasPorCobrar(sesion), CrearTasasCambio(), sesion, new SqlOrdenCasheaDataSource());

    /// <summary>El emisor fiscal de esta instalación (ver Services/Fiscal/EmisoresFiscales.cs).</summary>
    public static Services.Fiscal.IEmisorFiscal CrearEmisorFiscal() =>
        _emisorFiscal ??= Services.Fiscal.EmisoresFiscales.Crear();

    public static IArticuloDataSource CrearArticulos() =>
        _articulos ??= new SqlArticuloDataSource();

    public static RecetasVentaService CrearRecetas(ISesionActual sesion) =>
        new(new SqlRecetaVentaDataSource(), CrearArticulos(), sesion);

    public static IEntradaInventarioDataSource CrearEntradasInventario() =>
        _entradasInventario ??= new SqlEntradaInventarioDataSource();

    public static ISalidaInventarioDataSource CrearSalidasInventario() =>
        _salidasInventario ??= new SqlSalidaInventarioDataSource();

    public static IAuthService CrearAuth() =>
        _auth ??= new AuthService(CrearUsuarios());

    /// <summary>
    /// Preferencias de la maquina. No es una fuente de datos del negocio, pero se compone aqui
    /// por el mismo motivo que las demas: es el unico sitio donde se decide la implementacion.
    /// </summary>
    public static IAjustesStore CrearAjustesStore() =>
        _ajustesStore ??= new AjustesStoreJson();
}
