using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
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
                ValidarDescuentoEnRegistroYDetalle();
                ValidarFiltroDiarioDeVentas(app);
                ValidarBotonCashea(app);
                ValidarEdicionDeReceta(app, TipoDocumentoVenta.Factura);
                ValidarEdicionDeReceta(app, TipoDocumentoVenta.OrdenEntrega);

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
                ValidarCierreDeExpediente(app);
                RenderizarEditor(app, new RevisarZEditorViewModel(new JornadaCaja
                {
                    Dia = DateTime.Today, SerialEmisor = "SIM-Z"
                }) { Resultado = ResultadoRevisionZ.Emitido });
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
                    ValidarDescuentosEnAdministracion(app);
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

    private static void ValidarEdicionDeReceta(Application app, TipoDocumentoVenta tipo)
    {
        var montaje = Escenario.Montar(new VentasEnMemoria());
        var trabajo = montaje.Articulos.GetById(Escenario.ServicioMezclaId)!.Clonar();
        trabajo.PrecioVenta = 0m;
        trabajo.PorcentajeManoObra = 30m;
        montaje.Articulos.Update(trabajo);
        var plantilla = new RecetaVenta
        {
            Nombre = "Preparación de aceite", ServicioId = trabajo.Id,
            Materiales = [new MaterialRecetaVenta { ArticuloId = Escenario.AceiteId, Cantidad = 0.125m }]
        };
        var plantillaVacia = new RecetaVenta { Nombre = "Preparación a medida", ServicioId = trabajo.Id };
        var dialogo = new DialogosPiloto(app);
        var editor = new VentaEditorViewModel(new Venta { Tipo = tipo }, montaje.Articulos.GetAll().ToList(),
            montaje.Clientes, montaje.Ventas, 40m, dialogos: dialogo, leerRecetas: () => [plantilla, plantillaVacia]);
        var aceite = montaje.Articulos.GetById(Escenario.AceiteId)!.Clonar();
        aceite.Descripcion = "Aceite lubricante de múltiples grados para motores diésel de servicio pesado y maquinaria industrial";
        aceite.Categoria = "Lubricantes para maquinaria industrial";
        montaje.Articulos.Update(aceite);
        montaje.Entradas.Add(new EntradaInventario
        {
            Tipo = TipoEntrada.Ajuste, Estado = EstadoEntrada.Registrada,
            Lineas = [new EntradaInventarioLinea { ArticuloId = aceite.Id, Cantidad = 0.004m, CantidadPresentacion = 0.004m }]
        });
        var vista = new VentaEditorView { DataContext = editor };
        Renderizar(vista, 1440, 900);

        var botones = Elementos<Button>(vista).ToList();
        var recetaBoton = Assert.Single(botones, b => Equals(b.Content, "Editar receta"));
        Assert.Same(editor.EditarRecetaCommand, recetaBoton.Command);
        Assert.Same(botones.Single(b => b.Command == editor.CreditoYCortesiasCommand).Parent, recetaBoton.Parent);
        Assert.Equal(Visibility.Visible, recetaBoton.Visibility);
        Assert.False(recetaBoton.Command.CanExecute(null));
        editor.Buscador.Texto = "preparacion";
        Assert.Contains(editor.Buscador.Resultados, r => ReferenceEquals(r.Receta, plantilla));
        var resultado = Assert.Single(editor.Buscador.Resultados, r => ReferenceEquals(r.Receta, plantillaVacia));
        var buscadorVenta = Assert.Single(Elementos<ASO_ADMINIS.Desktop.Controls.BuscadorArticulos>(vista));
        var popupVenta = Assert.IsType<Popup>(buscadorVenta.FindName("Lista"));
        var resultadosVenta = Assert.IsAssignableFrom<FrameworkElement>(popupVenta.Child);
        Renderizar(resultadosVenta, 560, 300);
        Assert.Contains(Elementos<TextBlock>(resultadosVenta), t => t.Text == plantillaVacia.Nombre);
        dialogo.Preparar<RecetaEditorViewModel>(receta =>
        {
            var formulario = RenderizarEditor(app, receta, ancho: 500);
            receta.Buscador.Texto = "lubricante diésel";
            var encontrado = Assert.IsType<Articulo>(Assert.Single(receta.Buscador.Resultados).Articulo);
            Assert.Equal(aceite.Id, encontrado.Id);
            Assert.Equal(20.004m, encontrado.Existencia);
            var buscador = Assert.Single(Elementos<ASO_ADMINIS.Desktop.Controls.BuscadorArticulos>(formulario));
            var popup = Assert.IsType<Popup>(buscador.FindName("Lista"));
            var resultados = Assert.IsAssignableFrom<FrameworkElement>(popup.Child);
            Renderizar(resultados, 500, 300);
            var descripcion = Assert.Single(Elementos<TextBlock>(resultados), t => t.Text == aceite.Descripcion);
            Assert.Equal(TextWrapping.Wrap, descripcion.TextWrapping);
            Assert.True(descripcion.ActualHeight > descripcion.FontSize * 2);
            Assert.Contains(Elementos<TextBlock>(resultados), t => t.Text == encontrado.DisponibleTexto);
            receta.Buscador.CerrarCommand.Execute(null);
            Assert.Equal(plantillaVacia.Nombre, receta.Nombre);
            Assert.Equal(trabajo.Id, receta.Servicio!.Id);
            Assert.Empty(receta.Materiales);
            receta.GuardarCommand.Execute(null);
            Assert.Contains("Agregue al menos un material", receta.ErrorValidacion);
            receta.Buscador.Elegir(encontrado, 0.125m);
        });
        editor.Buscador.ResultadoSeleccionado = resultado;
        editor.Buscador.Confirmar();

        var material = Assert.Single(editor.Lineas, l => !l.EsManoDeObra);
        var grupo = Assert.IsType<Guid>(material.GrupoRecetaId);
        var lineas = Elementos<DataGrid>(vista).Single(g => ReferenceEquals(g.ItemsSource, editor.Lineas));
        lineas.SelectedItem = material;
        Assert.True(recetaBoton.Command.CanExecute(null));
        dialogo.Preparar<RecetaEditorViewModel>(receta =>
        {
            var formulario = RenderizarEditor(app, receta, ancho: 500);
            var fila = Assert.Single(receta.Materiales);
            var descripcion = Assert.Single(Elementos<TextBlock>(formulario), t => t.Text == aceite.Descripcion);
            Assert.Equal(TextWrapping.Wrap, descripcion.TextWrapping);
            Assert.True(descripcion.ActualHeight > descripcion.FontSize * 2);
            Assert.Contains(Elementos<TextBlock>(formulario), t => t.Text == fila.Disponible);
            var cantidad = Elementos<TextBox>(formulario).Single(c => ReferenceEquals(c.DataContext, fila));
            cantidad.SetCurrentValue(TextBox.TextProperty, 0.25m.ToString());
            Assert.Equal(0.25m, fila.CantidadValor);
        });
        recetaBoton.Command.Execute(null);

        var documento = editor.ObtenerResultado();
        Assert.Equal(tipo, documento.Tipo);
        Assert.Equal(2, documento.Lineas.Count);
        Assert.All(documento.Lineas, l => Assert.Equal(grupo, l.GrupoRecetaId));
        Assert.Equal(0.25m, Assert.Single(documento.Lineas, l => !l.EsServicio).Cantidad);
        Assert.Equal(15m, Assert.Single(documento.Lineas, l => l.EsServicio).PrecioUnitario);
        Assert.Equal(0.125m, Assert.Single(plantilla.Materiales).Cantidad);
        Assert.Empty(plantillaVacia.Materiales);
        Assert.Null(lineas.SelectedItem);
        Assert.False(recetaBoton.Command.CanExecute(null));
        var comprobante = ComprobanteNoFiscal.De(documento, montaje.OrganizacionActual, "", false);
        Assert.Equal(2, comprobante.Renglones.Count);
        Assert.All(comprobante.Renglones, r => Assert.Contains("Preparación a medida (1)", r.Descripcion));
        Assert.Equal(tipo == TipoDocumentoVenta.Factura, comprobante.MuestraAlicuota);
    }

    private static void ValidarDescuentoEnRegistroYDetalle()
    {
        var reglas = new FuenteEnMemoria<ReglaDescuentoPago>();
        reglas.Add(new ReglaDescuentoPago { Metodo = MetodoPago.Zelle, Porcentaje = 5m });
        var montaje = Escenario.Montar(new VentasEnMemoria(), reglas: reglas);
        var articulos = montaje.Articulos.GetAll().ToList();
        var editor = new VentaEditorViewModel(new Venta(), articulos, montaje.Clientes, montaje.Ventas, 40m);
        editor.AgregarArticulo(articulos.Single(a => a.Id == Escenario.ServicioMezclaId));
        var pago = editor.Pagos[0];
        pago.MetodoSeleccionado = pago.MetodosPago.Single(m => m.Valor == MetodoPago.Zelle);
        pago.Monto = "8";

        var registro = new VentaEditorView { DataContext = editor };
        Renderizar(registro, 1440, 900);
        var textosRegistro = Elementos<TextBlock>(registro).Where(texto => texto.Visibility == Visibility.Visible)
            .Select(texto => texto.Text).ToList();
        Assert.Contains("Subtotal antes de descuentos e impuestos", textosRegistro);
        Assert.Contains("Descuento por Zelle · 5 %", textosRegistro);
        Assert.Contains($"Bs. −{20m:N2}", textosRegistro);
        Assert.Contains("Subtotal después del descuento", textosRegistro);
        Assert.Contains($"Bs. {380m:N2}", textosRegistro);

        var detalle = new VentaDetalleView { DataContext = new VentaDetalleViewModel(editor.ObtenerResultado()) };
        Renderizar(detalle, 1440, 900);
        Assert.Contains(Elementos<TextBlock>(detalle), texto =>
            texto.Visibility == Visibility.Visible && texto.Text == "Descuento por Zelle · 5 %");
    }

    private static void ValidarCierreDeExpediente(Application app)
    {
        var ventas = new VentasEnMemoria();
        var servicio = Escenario.Montar(ventas).Ventas;
        var documento = servicio.RegistrarEnContingencia(Escenario.Borrador(), "Serie A 12", "00-000012", 1);
        var expediente = new ExpedienteContingenciaEditorViewModel(documento, servicio);
        var vista = RenderizarEditor(app, expediente);
        var confirmacion = Assert.Single(Elementos<CheckBox>(vista));
        var fechaReporte = Elementos<DatePicker>(vista).Last();
        Assert.False(fechaReporte.IsEnabled);

        confirmacion.SetCurrentValue(CheckBox.IsCheckedProperty, true);
        Assert.True(expediente.ReporteRealizado);
        Assert.True(fechaReporte.IsEnabled);

        bool? guardado = null;
        expediente.SolicitarCierre += (_, aceptado) => guardado = aceptado;
        expediente.GuardarCommand.Execute(null);

        Assert.True(guardado == true, expediente.ErrorValidacion);
        Assert.Equal(EstadoVenta.Registrada, ventas.GetById(documento.Id)!.Estado);
        Assert.Equal(DateTime.Today, ventas.GetById(documento.Id)!.FechaTransmision);
    }

    private static void ValidarFiltroDiarioDeVentas(Application app)
    {
        var fuente = new VentasEnMemoria();
        var hoy = DateTime.Today;
        fuente.Add(new Venta { Numero = "VTA-HOY", Fecha = hoy.AddHours(9), CajaId = 1 });
        fuente.Add(new Venta { Numero = "ODE-HOY", Fecha = hoy.AddHours(10), CajaId = 1, Tipo = TipoDocumentoVenta.OrdenEntrega });
        fuente.Add(new Venta { Numero = "VTA-AYER", Fecha = hoy.AddTicks(-1), CajaId = 1 });
        fuente.Add(new Venta { Numero = "VTA-OTRA-CAJA", Fecha = hoy, CajaId = 2 });

        var sesion = new SesionTotal { CajaActual = new Caja { Id = 1, Codigo = "CAJA-01", Activa = true } };
        sesion.Negados.Add(Permisos.Ventas.VerTodasLasCajas);
        var modulo = ModuloCatalogo.Modulos.Single(m => m.Clave == "Ventas");
        var pantalla = new VentasViewModel(modulo, modulo.Submodulos.Single(s => s.Clave == "Ventas.Registro"),
            fuente, new DialogosPiloto(app), sesion, new EmisorDePrueba());
        var vista = new VentasView { DataContext = pantalla };
        Renderizar(vista, 1440, 900);

        var selector = Assert.Single(Elementos<ASO_ADMINIS.Desktop.Controls.FiltroDropdown>(vista));
        string[] Numeros() => pantalla.ItemsView.Cast<Venta>().Select(v => v.Numero).OrderBy(n => n).ToArray();

        Assert.Equal("Hoy", selector.SelectedValue);
        Assert.Equal(["ODE-HOY", "VTA-HOY"], Numeros());

        selector.SetCurrentValue(Selector.SelectedValueProperty, "Todos");
        Assert.Equal(["ODE-HOY", "VTA-AYER", "VTA-HOY"], Numeros());
        pantalla.Recargar();
        Assert.Equal("Todos", selector.SelectedValue);
        Assert.Equal(["ODE-HOY", "VTA-AYER", "VTA-HOY"], Numeros());

        pantalla.TextoBusqueda = "AYER";
        Assert.Equal(["VTA-AYER"], Numeros());
        pantalla.TextoBusqueda = string.Empty;
        selector.SetCurrentValue(Selector.SelectedValueProperty, "Hoy");
        Assert.Equal(["ODE-HOY", "VTA-HOY"], Numeros());

        for (var i = 1; i <= 51; i++)
            fuente.Add(new Venta { Numero = $"PAG-{i:D2}", Fecha = hoy.AddHours(8), CajaId = 1, Total = 1m });
        pantalla.Recargar();
        Assert.Equal(50, pantalla.Items.Count);
        Assert.Equal("1–50 de 53", pantalla.RangoPaginaTexto);
        Assert.Equal("PAG-51", pantalla.Items[2].Numero);
        Assert.False(pantalla.PaginaAnteriorCommand.CanExecute(null));

        Pulsar(vista, "Siguiente");
        Assert.Equal("51–53 de 53", pantalla.RangoPaginaTexto);
        Assert.Equal(["PAG-03", "PAG-02", "PAG-01"], pantalla.Items.Select(v => v.Numero));
        Assert.False(pantalla.PaginaSiguienteCommand.CanExecute(null));
        Assert.Contains((51m).ToString("N2"), pantalla.Resumen);
        pantalla.Recargar();
        Assert.Equal("51–53 de 53", pantalla.RangoPaginaTexto);

        pantalla.TextoBusqueda = "PAG-50";
        Assert.Equal("PAG-50", Assert.Single(pantalla.Items).Numero);
        Assert.Equal("1–1 de 1", pantalla.RangoPaginaTexto);

        pantalla.TextoBusqueda = string.Empty;
        Pulsar(vista, "Siguiente");
        foreach (var venta in fuente.GetAll().Where(v => v.Numero.StartsWith("PAG-", StringComparison.Ordinal)).Take(4).ToList())
            fuente.Delete(venta.Id);
        pantalla.Recargar();
        Assert.Equal("1–49 de 49", pantalla.RangoPaginaTexto);
    }

    private static void ValidarBotonCashea(Application app)
    {
        var reglas = new FuenteEnMemoria<ReglaDescuentoPago>();
        reglas.Add(new ReglaDescuentoPago { Metodo = MetodoPago.EfectivoBs, Porcentaje = 10m });
        var montaje = Escenario.Montar(new VentasEnMemoria(), reglas: reglas,
            ordenesCashea: new FuenteEnMemoria<OrdenCashea>());
        var articulos = montaje.Articulos.GetAll().ToList();
        var dialogo = new DialogosPiloto(app);
        var factura = new VentaEditorViewModel(Escenario.Borrador(), articulos, montaje.Clientes,
            montaje.Ventas, 40m, dialogos: dialogo);
        factura.AgregarArticulo(articulos.First(a => a.Tipo == TipoArticulo.Servicio));
        var vistaFactura = new VentaEditorView { DataContext = factura };
        Renderizar(vistaFactura, 1440, 900);
        var boton = Elementos<Button>(vistaFactura).Single(b => b.Command == factura.HabilitarCasheaCommand);
        Assert.Equal(Visibility.Visible, boton.Visibility);
        Assert.True(boton.Command.CanExecute(boton.CommandParameter));
        montaje.OrganizacionActual.ContribuyenteEspecial = true;
        dialogo.Preparar<OrdenCasheaEditorViewModel>(e =>
        {
            e.Inicial = "100";
            Assert.Equal(300m, decimal.Parse(e.Financiado));
            var efectivo = e.Pagos[0];
            efectivo.MetodoSeleccionado = efectivo.MetodosPago.Single(m => m.Valor == MetodoPago.EfectivoBs);
            efectivo.Monto = "100";
            Assert.Equal(300m, decimal.Parse(e.Financiado));
            efectivo.Monto = string.Empty;
            e.AgregarPagoCommand.Execute(null);
            var pago = e.Pagos.Last();
            pago.MetodoSeleccionado = pago.MetodosPago.Single(m => m.Valor == MetodoPago.EfectivoDivisa);
            pago.Monto = "2";
            Assert.Equal(302.40m, decimal.Parse(e.Financiado));
            var vistaCashea = RenderizarEditor(app, e);
            var restoDivisas = Elementos<Button>(vistaCashea).Single(b =>
                Equals(b.Content, "Cobrar el resto") && ReferenceEquals(b.CommandParameter, pago));
            Assert.True(restoDivisas.Command!.CanExecute(pago));
            restoDivisas.Command.Execute(pago);
            Assert.Equal(2.5m, pago.MontoValor);
            e.Inicial = "120";
            var debito = e.Pagos.First();
            debito.MetodoSeleccionado = debito.MetodosPago.Single(m => m.Valor == MetodoPago.Debito);
            Assert.True(e.CobrarRestoCommand.CanExecute(debito));
            e.CobrarRestoCommand.Execute(debito);
            Assert.Equal(20m, debito.MontoValor);
            Assert.Equal(2.5m, pago.MontoValor);
            Assert.False(e.CobrarRestoCommand.CanExecute(debito));
        }, aceptar: false);
        boton.Command.Execute(boton.CommandParameter);
        Assert.DoesNotContain(factura.Pagos, p => p.EsPagoCashea);

        var borradorOrden = Escenario.Borrador();
        borradorOrden.Tipo = TipoDocumentoVenta.OrdenEntrega;
        var orden = new VentaEditorViewModel(borradorOrden, articulos, montaje.Clientes, montaje.Ventas, 40m);
        orden.AgregarArticulo(articulos.First(a => a.Tipo == TipoArticulo.Servicio));
        var vistaOrden = new VentaEditorView { DataContext = orden };
        Renderizar(vistaOrden, 1440, 900);
        var botonOrden = Elementos<Button>(vistaOrden).Single(b => b.Command == orden.HabilitarCasheaCommand);
        Assert.Equal(Visibility.Visible, botonOrden.Visibility);
        Assert.True(botonOrden.Command.CanExecute(botonOrden.CommandParameter));
        RenderizarEditor(app, new OrdenesCasheaViewModel(montaje.Ventas, 1, null, dialogo));
        RenderizarEditor(app, new ConfirmacionPagoCasheaViewModel("CAS-01", 100m, 300m));
        RenderizarEditor(app, new ConfirmacionVinculoCasheaViewModel("CAS-01", "FAC-01"));
    }

    private static void ValidarDescuentosEnAdministracion(Application app)
    {
        var reglas = new FuenteEnMemoria<ReglaDescuentoPago>();
        reglas.Add(new ReglaDescuentoPago { Metodo = MetodoPago.EfectivoBs, Porcentaje = 10m });
        reglas.Add(new ReglaDescuentoPago { Metodo = MetodoPago.Zelle, Porcentaje = 5.5m });
        var sesion = new SesionTotal();
        var organizacion = new Organizacion { Id = 1 };
        sesion.UsuarioActual!.OrganizacionId = organizacion.Id;
        sesion.UsuarioActual.Rol = Rol.AdministradorOrganizacion;
        var servicio = new DescuentosPorPagoService(reglas, sesion, () => organizacion);
        var dialogo = new DialogosPiloto(app);
        var administracion = new AdministracionViewModel(ModuloCatalogo.Administracion, dialogo, sesion, servicio);
        var vista = new AdministracionView { DataContext = administracion };
        Renderizar(vista, 1200, 800);
        var pestana = Elementos<RadioButton>(vista).Single(b => Equals(b.Content, "Ventas"));
        Assert.Equal(Visibility.Visible, pestana.Visibility);
        pestana.SetCurrentValue(RadioButton.IsCheckedProperty, true);
        Renderizar(vista, 1200, 800);
        Assert.True(administracion.MostrarVentas);
        var tabla = Assert.IsType<DataGrid>(vista.FindName("TablaDescuentos"));
        var estado = Assert.IsType<TextBlock>(vista.FindName("EstadoDescuentos"));
        Assert.Equal(Visibility.Visible, tabla.Visibility);
        Assert.Equal(Visibility.Collapsed, estado.Visibility);
        Assert.Collection(tabla.Items.Cast<AdministracionViewModel.FilaDescuentoPago>(),
            fila => Assert.Equal(new AdministracionViewModel.FilaDescuentoPago("Efectivo Bs", 10m), fila),
            fila => Assert.Equal(new AdministracionViewModel.FilaDescuentoPago("Zelle", 5.5m), fila));
        Assert.Equal("Zelle", Assert.IsType<TextBlock>(tabla.Columns[0].GetCellContent(tabla.Items[1])).Text);
        Assert.Matches(@"^5[.,]5$", Assert.IsType<TextBlock>(tabla.Columns[1].GetCellContent(tabla.Items[1])).Text);

        dialogo.Preparar<ReglaDescuentoEditorViewModel>(e =>
        {
            Assert.Equal(10m, e.PorcentajeValor);
            e.Porcentaje = "15";
        });
        Pulsar(vista, "Configurar descuentos");
        Assert.Equal(15m, reglas.GetAll().Single(r => r.Metodo == MetodoPago.EfectivoBs).Porcentaje);
        Assert.Equal(new AdministracionViewModel.FilaDescuentoPago("Efectivo Bs", 15m), tabla.Items[0]);

        dialogo.Preparar<ReglaDescuentoEditorViewModel>(e => e.Porcentaje = "0");
        Pulsar(vista, "Configurar descuentos");
        var restante = Assert.Single(tabla.Items.Cast<AdministracionViewModel.FilaDescuentoPago>());
        Assert.Equal(new AdministracionViewModel.FilaDescuentoPago("Zelle", 5.5m), restante);

        servicio.Guardar(MetodoPago.Zelle, 0m);
        administracion.Recargar();
        Renderizar(vista, 1200, 800);
        Assert.Empty(reglas.GetAll());
        Assert.Empty(tabla.Items);
        Assert.Equal(Visibility.Collapsed, tabla.Visibility);
        Assert.Equal(Visibility.Visible, estado.Visibility);
        Assert.Equal("No hay descuentos configurados.", estado.Text);

        sesion.UsuarioActual.Rol = Rol.Supervisor;
        var comoSupervisor = new AdministracionViewModel(ModuloCatalogo.Administracion, dialogo, sesion, servicio);
        var vistaSupervisor = new AdministracionView { DataContext = comoSupervisor };
        Renderizar(vistaSupervisor, 1200, 800);
        var pestanaRestringida = Elementos<RadioButton>(vistaSupervisor).Single(b => Equals(b.Content, "Ventas"));
        Assert.Equal(Visibility.Collapsed, pestanaRestringida.Visibility);
        Assert.False(comoSupervisor.ConfigurarDescuentosCommand.CanExecute(null));
        Assert.Throws<InvalidOperationException>(() => servicio.Guardar(MetodoPago.EfectivoBs, 5m));

        var configuracion = new ConfiguracionView { DataContext = new ConfiguracionViewModel(ModuloCatalogo.Configuracion) };
        Renderizar(configuracion, 1200, 800);
        Assert.DoesNotContain(Elementos<RadioButton>(configuracion), b => Equals(b.Content, "Ventas"));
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

    private static FrameworkElement RenderizarEditor(Application app, CrudEditorViewModelBase editor, int ancho = 640)
    {
        var plantilla = Assert.IsType<DataTemplate>(app.FindResource(new DataTemplateKey(editor.GetType())));
        var vista = Assert.IsAssignableFrom<FrameworkElement>(plantilla.LoadContent());
        vista.DataContext = editor;
        Renderizar(vista, ancho, 720);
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
