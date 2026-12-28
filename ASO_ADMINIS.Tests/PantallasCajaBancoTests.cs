using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using ASO_ADMINIS.Desktop.BD;
using ASO_ADMINIS.Desktop.Configuration;
using ASO_ADMINIS.Desktop.Models;
using ASO_ADMINIS.Desktop.Navigation;
using ASO_ADMINIS.Desktop.Services;
using ASO_ADMINIS.Desktop.Services.Fiscal;
using ASO_ADMINIS.Desktop.ViewModels;
using ASO_ADMINIS.Desktop.Views;

namespace ASO_ADMINIS.Tests;

public sealed partial class PantallasPasoCincoTests
{
    private static void ValidarCajaBancoEnLocalDb(Application app)
    {
        using var unidad = UnidadDeTrabajo.Usar(new UnidadDeTrabajoSql());
        var ambitoAnterior = Ambito.Actual;
        var organizacion = new Organizacion
        {
            Codigo = "PILOTO-TES", Nombre = "Piloto Caja Banco", RazonSocial = "Comercio de Prueba, C.A.",
            Rif = "J-00002961-0", DireccionFiscal = "Caracas"
        };
        Escenario.ConfigurarClave(organizacion);
        using (var db = new AsoAdminisDbContext())
        {
            db.Organizaciones.Add(organizacion);
            db.SaveChanges();
        }

        var sesion = new SesionActual();
        Ambito.Fijar(organizacion);
        try
        {
            var caja = new SqlCajaDataSource().Add(new Caja { Codigo = "PILOTO-01" });
            var usuario = new SqlUsuarioDataSource().Add(new Usuario
            {
                OrganizacionId = organizacion.Id, NombreUsuario = "supervisor-piloto-tes",
                NombreCompleto = "Supervisor piloto", Rol = Rol.Supervisor, CajaId = caja.Id
            });
            sesion.IniciarSesion(usuario);
            EjecutarPilotoCajaBanco(app, sesion);
        }
        finally
        {
            sesion.CerrarSesion();
            Ambito.Fijar(ambitoAnterior);
        }
    }

    private static void EjecutarPilotoCajaBanco(Application app, ISesionActual sesion)
    {
        Assert.Empty(Esquema.Actualizar());
        var dialogo = new DialogosPiloto(app);
        var fuentesVentas = new SqlVentaDataSource();
        var movimientos = new SqlMovimientoBancoDataSource();
        var cuentas = new SqlCuentaBancariaDataSource();
        var cuenta = cuentas.Add(new CuentaBancaria { Nombre = "Banco piloto Bs", Moneda = "Bs" });
        var usd = cuentas.Add(new CuentaBancaria { Nombre = "Banco piloto USD", Moneda = "USD" });
        var cliente = new SqlClienteDataSource().Add(new Cliente
        {
            Rif = "V-11111111", Nombre = "Cliente piloto", DireccionFiscal = "Caracas"
        });
        var articulo = new SqlArticuloDataSource().Add(new Articulo
        {
            Codigo = "PILOTO-TES", Descripcion = "Servicio exento", Tipo = TipoArticulo.Servicio,
            Alicuota = TipoAlicuota.Exento, PrecioVenta = 10m
        });
        new SqlTasaCambioDataSource().Add(new TasaCambio { Fecha = DateTime.Today, Valor = 40m });

        var ventasModulo = ModuloCatalogo.Modulos.Single(m => m.Clave == "Ventas");
        var finanzas = ModuloCatalogo.Modulos.Single(m => m.Clave == "Finanzas");
        Submodulo Sub(Modulo modulo, string clave) => modulo.Submodulos.Single(s => s.Clave == clave);
        var emisor = new EmisorFiscalSimulado(true, false,
            System.IO.Path.Combine(DiarioFiscal.Carpeta, $"piloto-{Guid.NewGuid():N}"));
        var cierre = new CierreViewModel(ventasModulo, Sub(ventasModulo, "Ventas.Cierre"), dialogo, sesion, emisor);
        var ventas = new VentasViewModel(ventasModulo, Sub(ventasModulo, "Ventas.Registro"), fuentesVentas, dialogo, sesion, emisor);
        var servicioCobrar = DataSourceFactory.CrearServicioCuentasPorCobrar(sesion);
        var cobrar = new CuentasPorCobrarViewModel(finanzas, Sub(finanzas, "Finanzas.CuentasPorCobrar"),
            new SqlCuentaPorCobrarDataSource(), servicioCobrar, dialogo, sesion);
        var banco = new BancoViewModel(finanzas, Sub(finanzas, "Finanzas.Banco"), dialogo, sesion);
        var vistaCierre = new CierreView { DataContext = cierre };
        var vistaVentas = new VentasView { DataContext = ventas };
        var vistaCobrar = new CuentasPorCobrarView { DataContext = cobrar };
        var vistaBanco = new BancoView { DataContext = banco };
        foreach (var vista in new FrameworkElement[] { vistaCierre, vistaVentas, vistaCobrar, vistaBanco })
            Renderizar(vista, 1440, 900);

        SeleccionarPestana(vistaBanco, "Cuentas");
        Assert.True(banco.MostrarCuentas);
        SeleccionarPestana(vistaBanco, "Pendientes de ingreso");
        Assert.True(banco.MostrarTesoreria);
        var vistaTesoreria = Elementos<TesoreriaView>(vistaBanco).Single();
        var tablaEntregas = Assert.IsType<DataGrid>(vistaTesoreria.FindName("TablaEntregas"));
        var tablaFondos = Assert.IsType<DataGrid>(vistaTesoreria.FindName("TablaFondos"));
        SeleccionarPestana(vistaBanco, "Movimientos");
        Assert.True(banco.MostrarMovimientos);
        banco.Movimientos.CuentaSeleccionada = banco.Movimientos.Cuentas.Single(c => c.Id == cuenta.Id);

        dialogo.Preparar<AbrirTurnoEditorViewModel>(e => e.FondoBs = "20");
        Pulsar(vistaCierre, "Abrir turno");
        Assert.Equal(20m, cierre.TurnoAbierto?.FondoBs);
        dialogo.Preparar<VentaEditorViewModel>(e =>
        {
            PrepararVenta(e);
            AgregarPago(e, MetodoPago.EfectivoBs, "100");
            AgregarPago(e, MetodoPago.PagoMovil, "50", "PM-PILOTO");
            AgregarPago(e, MetodoPago.Debito, "200");
            dialogo.Preparar<AccionVentaEditorViewModel>(accion =>
            {
                accion.PrimeraCuota = DateTime.Today.AddDays(15);
                accion.TomarClave = () => Escenario.ClaveMaestra;
            });
            e.CreditoYCortesiasCommand.Execute(null);
        });
        Pulsar(vistaVentas, "Nueva venta");
        var factura = Assert.Single(fuentesVentas.GetAll());
        Assert.Equal(400m, factura.Total);
        Assert.All(factura.Pagos, pago => Assert.Null(pago.CuentaBancariaId));
        Assert.Empty(Assert.Single(factura.Pagos, pago => pago.Metodo == MetodoPago.Debito).Referencia);
        Assert.Equal(50m, servicioCobrar.DeLaFactura(factura.Id)?.SaldoBs);
        Assert.Empty(movimientos.GetByCuenta(cuenta.Id));
        SeleccionarPestana(vistaBanco, "Pendientes de ingreso");
        Assert.Equal(2, banco.Tesoreria.Fondos.Count);

        cobrar.Recargar();
        var tablaCobros = Assert.IsType<DataGrid>(vistaCobrar.FindName("TablaCuentas"));
        SeleccionarFila(tablaCobros, Assert.Single(cobrar.Items));
        dialogo.Preparar<CobroClienteEditorViewModel>(e =>
        {
            e.MetodoSeleccionado = e.Metodos.Single(m => m.Valor == MetodoPago.Debito);
            e.Monto = "50";
        });
        Pulsar(vistaCobrar, "Registrar cobro");
        var cxc = servicioCobrar.DeLaFactura(factura.Id)!;
        Assert.Equal(EstadoCuentaPorCobrar.Cobrada, cxc.Estado);
        var recibo = Assert.Single(servicioCobrar.Cobros(cxc.Id));
        Assert.Equal(factura.TurnoId, recibo.TurnoId);
        Assert.Null(recibo.CuentaBancariaId);
        Assert.Empty(recibo.Referencia);
        Assert.Empty(movimientos.GetByCuenta(cuenta.Id));

        cierre.Recargar();
        dialogo.Preparar<CerrarTurnoEditorViewModel>(e =>
        {
            Assert.Equal(120m, e.EsperadoBs);
            e.ContadoBs = "120";
        });
        Pulsar(vistaCierre, "Cerrar turno");
        Assert.Contains("Cuadra.", dialogo.UltimoAviso);
        banco.Tesoreria.Recargar();
        var entrega = Assert.Single(banco.Tesoreria.Entregas);
        SeleccionarFila(tablaEntregas, entrega);
        dialogo.Preparar<EntregaEfectivoEditorViewModel>(e => e.Monto = "60");
        Pulsar(vistaTesoreria, "Registrar entrega");
        banco.Tesoreria.IncluirEntregasRegistradas = true;
        Assert.Equal(60m, Assert.Single(banco.Tesoreria.Entregas).Fondo);

        var efectivo = ObtenerFondo(f => f.Tipo == TipoIngresoTesoreria.Deposito);
        Assert.Equal(60m, efectivo.Monto);
        Registrar(efectivo, e =>
        {
            Assert.DoesNotContain(e.Cuentas, c => c.Id == usd.Id);
            e.Referencia = "DEP-INVALIDO";
            Assert.Single(e.Filas).Monto = "61";
        }, aceptar: false);
        Assert.Empty(movimientos.GetByCuenta(cuenta.Id));
        Assert.Equal(60m, ObtenerFondo(f => f.Tipo == TipoIngresoTesoreria.Deposito).Monto);
        Registrar(efectivo, e =>
        {
            e.Referencia = "DEP-PILOTO";
            Assert.Single(e.Filas).Monto = "40";
        });
        Registrar(ObtenerFondo(f => f.Tipo == TipoIngresoTesoreria.Deposito), e => e.Referencia = "DEP-PILOTO");
        Assert.Contains("referencia ya tiene una entrada", dialogo.UltimoAviso);
        Assert.Equal(40m, Assert.Single(movimientos.GetByCuenta(cuenta.Id)).Monto);
        Assert.Equal(20m, ObtenerFondo(f => f.Tipo == TipoIngresoTesoreria.Deposito).Monto);

        Registrar(ObtenerFondo(f => f.Tipo == TipoIngresoTesoreria.AbonoDirecto), _ => { });
        var pagoPunto = ObtenerFondo(f => f.Origen == OrigenFondos.PagoFactura && f.Tipo == TipoIngresoTesoreria.LiquidacionPunto);
        var filaPunto = Assert.Single(banco.Tesoreria.FilasFondos, f => f.Pagos.Contains(pagoPunto));
        Assert.Equal(250m, filaPunto.Monto);
        Assert.Empty(pagoPunto.Referencia);
        Assert.Null(pagoPunto.CuentaId);
        Assert.Contains($"Turno Nº {factura.TurnoId}", filaPunto.Documento);
        var tesoreria = DataSourceFactory.CrearTesoreria(sesion);
        Assert.Throws<InvalidOperationException>(() => tesoreria.RegistrarIngreso(
            TipoIngresoTesoreria.LiquidacionPunto, new AsientoBanco(usd.Id, DateTime.Today, "USD-INVALIDO"), 0m,
            [new AplicacionIngresoTesoreria { Origen = pagoPunto.Origen, OrigenId = pagoPunto.OrigenId, Monto = pagoPunto.Monto }]));
        Assert.Empty(movimientos.GetByCuenta(usd.Id));
        Assert.Contains(tesoreria.FondosPendientes(), f => f.Origen == pagoPunto.Origen && f.OrigenId == pagoPunto.OrigenId);
        Registrar(pagoPunto, e =>
        {
            Assert.DoesNotContain(e.Cuentas, c => c.Id == usd.Id);
            Assert.All(e.Filas, fila => Assert.False(fila.Incluida));
            Assert.Equal(2, e.Filas.Count);
            foreach (var fila in e.Filas)
                fila.Incluida = true;
            e.Comision = "10";
            e.Referencia = "NETO-PILOTO";
            Assert.Equal(250m, e.Aplicaciones().Sum(a => a.Monto));
        });

        SeleccionarPestana(vistaBanco, "Movimientos");
        banco.Recargar();
        var tablaMovimientos = Assert.IsType<DataGrid>(vistaBanco.FindName("TablaMovimientos"));
        var asientos = movimientos.GetByCuenta(cuenta.Id).ToDictionary(m => m.Referencia);
        Assert.Equal(3, asientos.Count);
        Assert.Equal(50m, asientos["PM-PILOTO"].Monto);
        Assert.Equal(240m, asientos["NETO-PILOTO"].Monto);
        AbrirOrigen(asientos["DEP-PILOTO"], factura.NumeroFiscalTexto, "Cobros en efectivo del turno");
        AbrirOrigen(asientos["NETO-PILOTO"], factura.NumeroFiscalTexto, recibo.Numero, $"Comisión {10m:N2}", $"Turno Nº {factura.TurnoId}");
        foreach (var asiento in asientos.Values)
        {
            SeleccionarFila(tablaMovimientos, banco.Movimientos.Items.Single(m => m.Id == asiento.Id));
            Pulsar(vistaBanco, "Conciliar");
            banco.Recargar();
        }
        Assert.Equal(330m, banco.Movimientos.SaldoLibro);
        Assert.Equal(330m, banco.Movimientos.SaldoConciliado);
        SeleccionarPestana(vistaBanco, "Pendientes de ingreso");
        Assert.Equal(20m, Assert.Single(banco.Tesoreria.Fondos).Monto);

        dialogo.Preparar<AbrirTurnoEditorViewModel>(e => e.FondoBs = "0");
        Pulsar(vistaCierre, "Abrir turno");
        dialogo.Preparar<VentaEditorViewModel>(e =>
        {
            PrepararVenta(e);
            Assert.False(e.EsFactura);
            AgregarPago(e, MetodoPago.Transferencia, "400", "MANUAL-PILOTO");
        });
        dialogo.TipoVenta = TipoDocumentoVenta.OrdenEntrega;
        dialogo.AccionOde = AccionComprobanteOde.Ver;
        Pulsar(vistaVentas, "Nueva venta");
        var orden = Assert.Single(fuentesVentas.GetAll(), v => v.EsOrdenEntrega);
        Assert.StartsWith("ODE-", orden.Numero);
        Assert.Equal(orden.Numero, dialogo.OrdenVista?.Numero);
        Assert.Empty(orden.NumeroFiscal);
        var tablaVentas = Assert.IsType<DataGrid>(vistaVentas.FindName("TablaVentas"));
        var ordenEnRegistro = Assert.Single(ventas.Items, v => v.Id == orden.Id);
        tablaVentas.ScrollIntoView(ordenEnRegistro);
        tablaVentas.UpdateLayout();
        var filaOrden = Assert.IsType<DataGridRow>(tablaVentas.ItemContainerGenerator.ContainerFromItem(ordenEnRegistro));
        Assert.Contains(Elementos<TextBlock>(filaOrden), texto => texto.Text == orden.Numero);

        var reportes = ModuloCatalogo.Modulos.Single(m => m.Clave == "Reportes");
        var libro = new LibroVentasViewModel(reportes, Sub(reportes, "Reportes.LibroVentas"));
        var vistaLibro = new LibroVentasView { DataContext = libro };
        Renderizar(vistaLibro, 1440, 900);
        var modo = Assert.IsType<ComboBox>(vistaLibro.FindName("SelectorModo"));
        var tablaLibro = Assert.IsType<DataGrid>(vistaLibro.FindName("TablaLibro"));
        var columnaInterno = Assert.Single(tablaLibro.Columns, c => Equals(c.Header, "N° interno"));
        Assert.Equal(Visibility.Collapsed, columnaInterno.Visibility);
        Assert.DoesNotContain(libro.Filas, f => f.NumeroInterno == orden.Numero);
        modo.SelectedIndex = 1;
        Assert.Equal(ModoLibroVentas.General, libro.Modo);
        Assert.Equal(Visibility.Visible, columnaInterno.Visibility);
        Assert.Contains(libro.Filas, f => f.NumeroInterno == orden.Numero);

        var manual = movimientos.Add(new MovimientoBanco
        {
            CuentaId = cuenta.Id, CuentaNombre = cuenta.Nombre, Tipo = TipoMovimientoBanco.Entrada,
            Monto = 400m, Fecha = DateTime.Today, Referencia = "MANUAL-PILOTO", Concepto = "Abono ya registrado",
            Estado = EstadoMovimientoBanco.Conciliado, FechaConciliacion = DateTime.Now, ConciliadoPorId = sesion.UsuarioActual!.Id
        });
        banco.Tesoreria.Recargar();
        var fondoOrden = ObtenerFondo(f => f.Referencia == manual.Referencia);
        Assert.Contains(orden.Numero, fondoOrden.Documento);
        Registrar(fondoOrden, e => e.VincularExistente = true);
        var vinculado = Assert.Single(movimientos.GetByCuenta(cuenta.Id), m => m.Referencia == manual.Referencia);
        Assert.Equal(manual.Id, vinculado.Id);
        Assert.Equal(OrigenMovimiento.IngresoTesoreria, vinculado.Origen);
        Assert.Equal(EstadoMovimientoBanco.Conciliado, vinculado.Estado);
        Assert.Equal(20m, Assert.Single(banco.Tesoreria.Fondos).Monto);

        var historico = new SqlCobroClienteDataSource().Add(new CobroCliente
        {
            Numero = "REC-PILOTO-ANTERIOR", Fecha = DateTime.Today, Metodo = MetodoPago.Debito,
            MontoBs = 25m, CuentaBancariaId = cuenta.Id, CuentaPorCobrarId = cxc.Id, VentaId = factura.Id,
            Referencia = "POS-PILOTO-ANTERIOR"
        });
        banco.Tesoreria.Recargar();
        var sinTurno = Assert.Single(banco.Tesoreria.FilasFondos, f => f.FaltaTurno);
        Assert.False(banco.Tesoreria.RegistrarIngresoCommand.CanExecute(sinTurno));
        SeleccionarFila(tablaFondos, sinTurno);
        dialogo.Preparar<AsignarTurnoPuntoEditorViewModel>(e => e.Turno = e.Turnos.Single(t => t.Id == factura.TurnoId));
        Pulsar(vistaTesoreria, "Asignar turno");
        Assert.DoesNotContain(banco.Tesoreria.FilasFondos, f => f.FaltaTurno);
        Assert.Equal(factura.TurnoId, ObtenerFondo(f => f.Origen == OrigenFondos.ReciboCliente && f.OrigenId == historico.Id).TurnoId);
        Assert.Equal(factura.TurnoId, Assert.Single(new SqlAsignacionTurnoPuntoDataSource().GetAll()).TurnoId);

        var ultimoTurno = cierre.TurnoAbierto!;
        dialogo.Preparar<CerrarTurnoEditorViewModel>(e =>
        {
            Assert.Equal("Cerrar jornada", e.TextoAccion);
            e.ContadoBs = "0";
        });
        Pulsar(vistaCierre, "Cerrar jornada");
        Assert.Contains("Reporte Z N°", dialogo.UltimoAviso);
        Assert.Null(cierre.TurnoAbierto);
        Assert.True(new SqlTurnoDataSource().GetById(ultimoTurno.Id)!.Cuadra);
        Assert.Contains("Jornada cerrada", cierre.JornadaTexto);
        var reporteZ = Assert.Single(cierre.Historial);
        Assert.True(reporteZ.Cuadra);
        Assert.Equal(reporteZ.NumeroZ, fuentesVentas.GetById(factura.Id)!.NumeroZ);
        Assert.Null(fuentesVentas.GetById(orden.Id)!.NumeroZ);

        void PrepararVenta(VentaEditorViewModel editor)
        {
            editor.UsarCliente(cliente);
            editor.AgregarArticulo(articulo);
        }

        void AgregarPago(VentaEditorViewModel editor, MetodoPago metodo, string monto, string referencia = "")
        {
            if (editor.Pagos.Last().MetodoSeleccionado is not null)
                editor.AgregarPagoCommand.Execute(null);
            var pago = editor.Pagos.Last();
            pago.MetodoSeleccionado = pago.MetodosPago.Single(m => m.Valor == metodo);
            pago.Monto = monto;
            pago.Referencia = referencia;
        }

        FondoPendiente ObtenerFondo(Predicate<FondoPendiente> filtro) => Assert.Single(banco.Tesoreria.Fondos, filtro);

        void Registrar(FondoPendiente fondo, Action<IngresoTesoreriaEditorViewModel> preparar, bool aceptar = true)
        {
            SeleccionarFila(tablaFondos, banco.Tesoreria.FilasFondos.Single(f => f.Pagos.Contains(fondo)));
            dialogo.Preparar(preparar, aceptar);
            Pulsar(vistaTesoreria, "Registrar entrada");
        }

        void AbrirOrigen(MovimientoBanco movimiento, params string[] textos)
        {
            SeleccionarFila(tablaMovimientos, banco.Movimientos.Items.Single(m => m.Id == movimiento.Id));
            dialogo.Preparar<DetalleIngresoTesoreriaViewModel>(e =>
            {
                foreach (var texto in textos)
                    Assert.Contains(texto, e.Contenido);
            });
            banco.Movimientos.AbrirCommand.Execute(null);
        }
    }

    private static void SeleccionarPestana(BancoView vista, string titulo)
    {
        var opcion = Elementos<RadioButton>(vista).Single(b => Equals(b.Content, titulo));
        opcion.SetCurrentValue(ToggleButton.IsCheckedProperty, true);
        Renderizar(vista, 1440, 900);
    }

    private static void SeleccionarFila(DataGrid tabla, object item) => tabla.SetCurrentValue(Selector.SelectedItemProperty, item);

    private static void Pulsar(FrameworkElement vista, string titulo)
    {
        var boton = Elementos<Button>(vista).Single(b => Equals(b.Content, titulo));
        Assert.True(boton.Command?.CanExecute(boton.CommandParameter), $"Botón deshabilitado: {titulo}");
        boton.Command!.Execute(boton.CommandParameter);
    }

    private static IEnumerable<T> Elementos<T>(DependencyObject padre) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(padre); i++)
        {
            var hijo = VisualTreeHelper.GetChild(padre, i);
            if (hijo is T elemento)
                yield return elemento;
            foreach (var descendiente in Elementos<T>(hijo))
                yield return descendiente;
        }
    }

    private sealed class DialogosPiloto(Application app) : IServicioDialogo
    {
        private Action<CrudEditorViewModelBase>? _preparar;
        private bool _aceptar;
        public TipoDocumentoVenta TipoVenta { get; set; } = TipoDocumentoVenta.Factura;
        public AccionComprobanteOde AccionOde { get; set; }
        public Venta? OrdenVista { get; private set; }
        public string UltimoAviso { get; private set; } = string.Empty;

        public void Preparar<T>(Action<T> preparar, bool aceptar = true) where T : CrudEditorViewModelBase
        {
            Assert.Null(_preparar);
            _preparar = editor => preparar(Assert.IsType<T>(editor));
            _aceptar = aceptar;
            UltimoAviso = string.Empty;
        }

        public bool MostrarEditor(CrudEditorViewModelBase editor)
        {
            if (editor is TipoVentaEditorViewModel tipo)
            {
                var selector = Assert.Single(Elementos<ComboBox>(RenderizarEditor(app, tipo)), c => c.Items.Count == 2);
                Assert.Equal(TipoDocumentoVenta.Factura, selector.SelectedValue);
                selector.SelectedValue = TipoVenta;
                Assert.Equal(TipoVenta, tipo.Tipo);
                return true;
            }

            if (editor is VentaDetalleViewModel { Documento.EsOrdenEntrega: true } detalle)
            {
                OrdenVista = detalle.Documento;
                RenderizarEditor(app, detalle);
                return false;
            }

            if (editor is CierreVentaEditorViewModel cierre)
            {
                var vista = RenderizarEditor(app, cierre);
                if (cierre.OfrecerComprobante)
                {
                    var selector = Assert.Single(Elementos<ComboBox>(vista), c => c.Items.Count == 3);
                    selector.SelectedValue = AccionOde;
                    Assert.Equal(AccionOde, cierre.AccionOde);
                }
                bool? confirmado = null;
                editor.SolicitarCierre += (_, aceptado) => confirmado = aceptado;
                editor.GuardarCommand.Execute(null);
                Assert.True(confirmado == true, editor.ErrorValidacion);
                return true;
            }

            Assert.NotNull(_preparar);
            var preparar = _preparar;
            _preparar = null;
            preparar(editor);
            RenderizarEditor(app, editor);
            bool? guardado = null;
            editor.SolicitarCierre += (_, aceptado) => guardado = aceptado;
            editor.GuardarCommand.Execute(null);
            if (_aceptar)
                Assert.True(guardado == true, editor.ErrorValidacion);
            else
            {
                Assert.Null(guardado);
                Assert.False(string.IsNullOrWhiteSpace(editor.ErrorValidacion));
            }
            return guardado == true;
        }

        public bool Confirmar(string titulo, string mensaje) => throw new InvalidOperationException(titulo);
        public void Informar(string titulo, string mensaje) => UltimoAviso = $"{titulo}: {mensaje}";
    }
}
