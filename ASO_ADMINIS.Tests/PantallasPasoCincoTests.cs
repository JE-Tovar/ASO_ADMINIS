using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ASO_ADMINIS.Desktop;
using ASO_ADMINIS.Desktop.BD;
using ASO_ADMINIS.Desktop.Models;
using ASO_ADMINIS.Desktop.Navigation;
using ASO_ADMINIS.Desktop.Services;
using ASO_ADMINIS.Desktop.ViewModels;
using ASO_ADMINIS.Desktop.Views;

namespace ASO_ADMINIS.Tests;

[Collection("SQL")]
public sealed partial class PantallasPasoCincoTests
{
    [Fact]
    public void Wpf_carga_y_renderiza_los_editores_y_la_ficha_de_articulo()
    {
        Exception? error = null;
        var hilo = new Thread(() =>
        {
            var app = new App();
            try
            {
                app.InitializeComponent();
                var ventas = new VentasEnMemoria();
                var montaje = Escenario.Montar(ventas);
                var editor = new VentaEditorViewModel(Escenario.Borrador(), montaje.Articulos.GetAll().ToList(),
                    montaje.Clientes, montaje.Ventas, 40m);
                editor.CondicionSeleccionada = editor.Condiciones.Single(c => c.Valor == CondicionVenta.Credito);
                editor.NumeroCuotas = "3";
                Renderizar(new VentaEditorView { DataContext = editor }, 1440, 900);

                var cuenta = new CuentaBancaria { Id = 1, Nombre = "Banco", Moneda = "Bs" };
                var cuentaUsd = new CuentaBancaria { Id = 2, Nombre = "Divisas", Moneda = "US$" };
                RenderizarEditor(app, new AbonoProveedorEditorViewModel(
                    new FacturaProveedor { NumeroDocumento = "F-01", Monto = 200m },
                    [cuenta, cuentaUsd], _ => new TasaCambio { Valor = 40m }, true));
                var deuda = new CuentaPorCobrar
                {
                    Id = 2, ClienteId = 1, TotalFacturaBs = 100m, SaldoBs = 100m, NumeroFactura = "F-02",
                    FechaVencimiento = DateTime.Today.AddDays(7), FechaPrimeraCuota = DateTime.Today,
                    NumeroCuotas = 2, FrecuenciaCuotas = FrecuenciaCuotas.Semanal
                };
                RenderizarEditor(app, new AplicarSaldoClienteEditorViewModel(
                    new CuentaPorCobrar { Id = 1, SaldoBs = -50m, NumeroFactura = "F-01" }, [deuda]));
                RenderizarEditor(app, new CuentaPorCobrarDetalleViewModel(deuda, montaje.CuentasPorCobrar,
                    new ServicioDialogo(), montaje.Sesion));
                foreach (var tipo in Enum.GetValues<OperacionVenta>())
                    RenderizarEditor(app, new OperacionVentaEditorViewModel(tipo, "F0001", 100m, [cuenta]));
                RenderizarEditor(app, new ReglaDescuentoEditorViewModel([]));
                RenderizarEditor(app, new TransferenciaEditorViewModel([cuenta, cuentaUsd], cuenta, _ => 40m)
                {
                    CuentaDestino = cuentaUsd, Monto = "400", Acreditado = "10", Referencia = "FX-PANTALLA"
                });
                RenderizarEditor(app, new CargoClienteEditorViewModel([]));
                RenderizarEditor(app, new RetencionIslrEditorViewModel(deuda, [deuda]));
                RenderizarEditor(app, new ClienteEditorViewModel(new Cliente(), montaje.ClientesFuente, true));

                var tesoreria = new TesoreriaService(montaje.TurnosFuente, ventas, montaje.CobrosFuente,
                    new FuenteEnMemoria<EntregaEfectivo>(), new FuenteEnMemoria<IngresoTesoreria>(),
                    montaje.MovimientosBancoFuente, montaje.Banco, montaje.Sesion);
                var pendientes = new TesoreriaViewModel(tesoreria, new ServicioDialogo());
                pendientes.Recargar();
                Renderizar(new TesoreriaView { DataContext = pendientes }, 1440, 900);
                RenderizarEditor(app, new EntregaEfectivoEditorViewModel(new EntregaPendiente(
                    1, DateTime.Today, "CAJA-01", "Cajero", MonedaGasto.Bs, 100m, 0m)));
                var fondo = new FondoPendiente(OrigenFondos.EntregaTurno, 1, TipoIngresoTesoreria.Deposito,
                    DateTime.Today, "Turno Nº 1", "CAJA-01", MonedaGasto.Bs, null, string.Empty, 100m);
                RenderizarEditor(app, new IngresoTesoreriaEditorViewModel(fondo, [fondo], [cuenta]));
                RenderizarEditor(app, new DetalleIngresoTesoreriaViewModel("Turno Nº 1 · 100,00 Bs"));

                var articulo = new Articulo { Codigo = "A-01", Descripcion = "Artículo de prueba" };
                var pixeles = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[] { 1, 2, 3, 255 }, 4);
                var codificador = new PngBitmapEncoder();
                codificador.Frames.Add(BitmapFrame.Create(pixeles));
                using var png = new System.IO.MemoryStream();
                codificador.Save(png);
                var ficha = new ArticuloDetalleViewModel(articulo, png.ToArray());
                Assert.NotNull(ficha.Imagen);
                RenderizarEditor(app, ficha);
                if (Environment.GetEnvironmentVariable("ASO_PRUEBAS_SQL") == "1")
                {
                    ValidarVistaPreviaAlmacen(png.ToArray());
                    RenderizarFinanzasEnLocalDb();
                    ValidarCajaBancoEnLocalDb(app);
                }
            }
            catch (Exception ex)
            {
                error = ex;
            }
            finally
            {
                app.Shutdown();
            }
        });
        hilo.SetApartmentState(ApartmentState.STA);
        hilo.Start();
        hilo.Join();
        Assert.Null(error);
    }

    private static void ValidarVistaPreviaAlmacen(byte[] png)
    {
        var fuente = new SqlArticuloDataSource();
        var conFoto = fuente.Add(new Articulo
        {
            Codigo = "00-FOTO-UI", Descripcion = "Artículo con foto", CambiarFoto = true, FotoPendiente = png
        });
        var sinFoto = fuente.Add(new Articulo { Codigo = "01-FOTO-UI", Descripcion = "Artículo sin foto" });
        var modulo = ModuloCatalogo.Modulos.Single(m => m.Clave == "Inventario");
        var vm = new AlmacenViewModel(modulo, modulo.Submodulos.Single(s => s.Clave == "Inventario.Almacen"));
        try
        {
            var vista = new AlmacenView { DataContext = vm };
            Renderizar(vista, 1440, 900);
            var tabla = Assert.IsType<DataGrid>(vista.FindName("TablaArticulos"));

            DataGridRow FilaDe(Articulo articulo)
            {
                var item = vm.Items.Single(a => a.Id == articulo.Id);
                tabla.ScrollIntoView(item);
                tabla.UpdateLayout();
                return Assert.IsType<DataGridRow>(tabla.ItemContainerGenerator.ContainerFromItem(item));
            }

            var filaConFoto = FilaDe(conFoto);
            var tooltip = Assert.IsType<ToolTip>(filaConFoto.ToolTip);
            Assert.Null(Assert.IsType<Image>(tooltip.Content).Source);
            var codigoConFoto = Elementos<TextBlock>(filaConFoto).First(t => t.Text == conFoto.Codigo);
            Assert.False(ToolTipService.GetIsEnabled(codigoConFoto));
            Assert.NotNull(vm.CargarVistaPrevia(Assert.IsType<Articulo>(filaConFoto.Item)));

            var filaSinFoto = FilaDe(sinFoto);
            Assert.Null(filaSinFoto.ToolTip);
            var codigoSinFoto = Elementos<TextBlock>(filaSinFoto).First(t => t.Text == sinFoto.Codigo);
            Assert.True(ToolTipService.GetIsEnabled(codigoSinFoto));
            Assert.Null(vm.CargarVistaPrevia(Assert.IsType<Articulo>(filaSinFoto.Item)));
        }
        finally
        {
            vm.Desconectar();
        }
    }

    private static void RenderizarFinanzasEnLocalDb()
    {
        var cuentas = new SqlCuentaBancariaDataSource();
        cuentas.Add(new CuentaBancaria { Nombre = "Caja prueba UI Bs", Moneda = "Bs", SaldoInicial = 500m });
        cuentas.Add(new CuentaBancaria { Nombre = "Caja prueba UI USD", Moneda = "USD", SaldoInicial = 25m });
        new SqlFacturaProveedorDataSource().Add(new FacturaProveedor
        {
            NumeroDocumento = $"UI-{Guid.NewGuid():N}", ProveedorNombre = "Proveedor de prueba",
            Monto = 10m, MonedaDeuda = MonedaGasto.Usd, FechaEmision = DateTime.Today
        });
        new SqlCuentaPorCobrarDataSource().Add(new CuentaPorCobrar
        {
            VentaId = -11050, ClienteId = 101, NumeroFactura = "CRÉDITO-UI", Estado = EstadoCuentaPorCobrar.Pendiente,
            FechaVencimiento = DateTime.Today.AddDays(10), SaldoBs = 180m, TotalFacturaBs = 180m
        });

        var modulo = ModuloCatalogo.Modulos.Single(m => m.Clave == "Finanzas");
        Submodulo SubmoduloDe(string clave) => modulo.Submodulos.Single(s => s.Clave == clave);
        var banco = new BancoViewModel(modulo, SubmoduloDe("Finanzas.Banco")) { VistaActual = BancoViewModel.VistaCuentas };
        var pagar = new CuentasPorPagarViewModel(modulo, SubmoduloDe("Finanzas.CuentasPorPagar"));
        var cobrar = new CuentasPorCobrarViewModel(modulo, SubmoduloDe("Finanzas.CuentasPorCobrar"));
        try
        {
            Assert.Contains("Bs", banco.Cuentas.ResumenDisponible);
            Assert.Contains("US$", banco.Cuentas.ResumenDisponible);
            Assert.Contains("US$", pagar.Facturas.ResumenDeuda);
            Assert.Contains("1–30", cobrar.AntiguedadTexto);
            Renderizar(new BancoView { DataContext = banco }, 1440, 900);
            banco.VistaActual = BancoViewModel.VistaTesoreria;
            Renderizar(new BancoView { DataContext = banco }, 1440, 900);
            Renderizar(new CuentasPorPagarView { DataContext = pagar }, 1440, 900);
            Renderizar(new CuentasPorCobrarView { DataContext = cobrar }, 1440, 900);
        }
        finally
        {
            banco.Desconectar();
            pagar.Desconectar();
            cobrar.Desconectar();
        }
    }

    private static FrameworkElement RenderizarEditor(Application app, CrudEditorViewModelBase editor)
    {
        var plantilla = Assert.IsType<DataTemplate>(app.FindResource(new DataTemplateKey(editor.GetType())));
        var vista = Assert.IsAssignableFrom<FrameworkElement>(plantilla.LoadContent());
        vista.DataContext = editor;
        Renderizar(vista, 640, 720);
        return vista;
    }

    private static void Renderizar(FrameworkElement vista, int ancho, int alto)
    {
        vista.Measure(new Size(ancho, alto));
        vista.Arrange(new Rect(0, 0, ancho, alto));
        vista.UpdateLayout();
        Assert.True(vista.DesiredSize.Width > 0);
        Assert.True(vista.DesiredSize.Height > 0);
        var render = new RenderTargetBitmap(ancho, alto, 96, 96, PixelFormats.Pbgra32);
        render.Render(vista);
    }
}
